// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Controls;
using System.Xml;
using System.Xml.Linq;
using MiniExcelLibs;

namespace QuickLook.Plugin.OfficeViewer;

/// <summary>
/// v3.13.0: renders a workbook as a paper-like table.
/// <para>
/// v5.7.0: three things the preview used to hide:
/// </para>
/// <list type="bullet">
/// <item><description>the worksheets. Only the first one was ever shown; the rail lists all of them (the reason
/// it is usually empty is that most workbooks have one sheet, and then there is nothing to choose);</description></item>
/// <item><description>the rows. The page always showed rows 1-300 and said nothing about it - one test workbook
/// has 66,353 of them. The footer now reports the range and the total, and walks or jumps through the
/// file;</description></item>
/// <item><description>the sheet's name and row count are read straight from the package (the workbook part and
/// each worksheet's dimension), so no cell has to be parsed to know what is there.</description></item>
/// </list>
/// </summary>
public sealed class SpreadsheetPanel : OfficePanelBase, QuickLook.Common.Plugin.IFullBleedEmbeddedPreview
{
    private const int WindowRows = 300;
    private const int MaxColumns = 50;
    private static readonly XNamespace Xdr =
        "http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing";
    private static readonly XNamespace A =
        "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace C =
        "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace R =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace Rel =
        "http://schemas.openxmlformats.org/package/2006/relationships";

    private readonly string _path;
    private readonly List<SheetInfo> _sheets;
    private string _sheet;
    private int _start;

    public SpreadsheetPanel(string path)
    {
        _path = path;
        _sheets = ReadSheets(path);
        _sheet = _sheets.Count > 0 ? _sheets[0].Name : null;
        Render();
    }

    /// <summary>One worksheet: what it is called and how many rows it has.</summary>
    internal sealed record SheetInfo(string Name, int RowCount);

    private sealed record SpreadsheetCell(
        int Column,
        string Text,
        string Formula,
        bool WrapText,
        string HorizontalAlignment,
        bool IsNumeric,
        string StyleCss);

    private sealed record SpreadsheetRow(
        int Number,
        IReadOnlyList<SpreadsheetCell> Cells,
        double? HeightPixels);

    private sealed record ColumnLayout(int WidthPixels, bool Hidden, int StyleIndex);

    private sealed record CellFormat(
        int NumberFormatId,
        string FormatCode,
        bool WrapText,
        string HorizontalAlignment,
        string StyleCss = null)
    {
        public static CellFormat Default { get; } =
            new(0, null, false, null, null);
    }

    private sealed record MergedRange(int StartRow, int StartColumn, int EndRow, int EndColumn);

    // Index only the visible portion. A merge crossing a page break needs a
    // placeholder on the next page, or the cells to its right shift left.
    private static MergedRange[,] IndexMerges(
        SpreadsheetPage page, List<SpreadsheetRow> rows, List<int> columns, CancellationToken cancellation)
    {
        if (page.MergedRanges.Count == 0 || rows.Count == 0 || columns.Count == 0)
            return null;

        var index = new MergedRange[rows.Count, columns.Count];
        var numbers = rows.Select(row => row.Number).ToList();
        foreach (var range in page.MergedRanges)
        {
            cancellation.ThrowIfCancellationRequested();
            var first = LowerBound(numbers, range.StartRow);
            var left = LowerBound(columns, range.StartColumn);
            if (first == rows.Count || numbers[first] > range.EndRow ||
                left == columns.Count || columns[left] > range.EndColumn)
                continue;

            int last = first, right = left;
            while (last + 1 < rows.Count && numbers[last + 1] <= range.EndRow)
                last++;
            while (right + 1 < columns.Count && columns[right + 1] <= range.EndColumn)
                right++;

            var visible = new MergedRange(first, left, last, right);
            for (int r = first; r <= last; r++)
                for (int c = left; c <= right; c++)
                    index[r, c] ??= visible;
        }
        return index;

        static int LowerBound(List<int> values, int value)
        {
            int position = values.BinarySearch(value);
            return position < 0 ? ~position : position;
        }
    }

    private sealed record SheetMetadata(
        IReadOnlyList<MergedRange> MergedRanges,
        IReadOnlyDictionary<(int Row, int Column), string> Formulas,
        IReadOnlyList<ColumnLayout> Columns,
        IReadOnlyDictionary<(int Row, int Column), CellFormat> CellFormats,
        IReadOnlyDictionary<int, double> RowHeights,
        IReadOnlyDictionary<int, int> RowStyles,
        IReadOnlySet<int> HiddenRows,
        int FreezeRows,
        int FreezeColumns,
        bool ShowGridLines,
        IReadOnlyList<SheetDrawing> Drawings)
    {
        public static SheetMetadata Empty { get; } =
            new(
                [],
                new Dictionary<(int Row, int Column), string>(),
                CreateDefaultColumns(),
                new Dictionary<(int Row, int Column), CellFormat>(),
                new Dictionary<int, double>(),
                new Dictionary<int, int>(),
                new HashSet<int>(),
                0,
                0,
                true,
                []);
    }

    private sealed record SpreadsheetPage(
        IReadOnlyList<SpreadsheetRow> Rows,
        IReadOnlyList<MergedRange> MergedRanges,
        IReadOnlyList<ColumnLayout> Columns,
        IReadOnlySet<int> HiddenRows,
        int FreezeRows,
        int FreezeColumns,
        bool ShowGridLines,
        IReadOnlyList<SheetDrawing> Drawings);

    private sealed record SheetDrawing(
        string Kind,
        string Caption,
        string Content,
        DrawingPlacement Placement,
        string Transform,
        int ZOrder,
        string StyleCss);

    private sealed record DrawingPlacement(
        int FromColumn,
        double FromColumnOffset,
        int FromRow,
        double FromRowOffset,
        int? ToColumn,
        double ToColumnOffset,
        int? ToRow,
        double ToRowOffset,
        double Width,
        double Height)
    {
        public int LastRow => ToRow ?? FromRow;

        public int LastColumn => ToColumn ?? FromColumn;
    }

    private static IReadOnlyList<ColumnLayout> CreateDefaultColumns()
        => Enumerable.Range(0, MaxColumns)
            .Select(_ => new ColumnLayout(96, false, -1))
            .ToList();

    private void Render()
    {
        var path = _path;
        var sheet = _sheet;
        var start = _start;
        var sheets = _sheets;
        NavigateAsync(token =>
        {
            // Each page owns its pictures. A stale page can be discarded independently.
            var folder = OfficeImageStore.CreateFolder();
            try
            {
                return BuildContent(path, sheet, start, sheets, folder, ImageHost, token);
            }
            catch
            {
                OfficeImageStore.Cleanup(folder);
                throw;
            }
        });
    }

    internal static OfficePanelContent BuildContent(
        string path,
        string sheet,
        int start,
        IReadOnlyList<SheetInfo> sheets,
        string imageFolder = null,
        string imageHost = null,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        var page = ReadRows(path, sheet, start, imageFolder, imageHost, cancellation, out var error);
        cancellation.ThrowIfCancellationRequested();
        if (page is null)
        {
            var detail = OfficeFailureDetails.Describe(error);
            return new OfficePanelContent
            {
                Html = OfficeErrorPage.BuildForFile(
                    path,
                    "This workbook cannot be read.",
                    detail),
                RenderError = error ?? new InvalidDataException("The workbook returned no readable rows."),
                ImageFolder = imageFolder,
            };
        }

        var total = sheets.FirstOrDefault(s => string.Equals(s.Name, sheet, StringComparison.OrdinalIgnoreCase))
            ?.RowCount ?? 0;
        var navigation = sheets.Count > 1
            ? sheets.Select(s => new OfficeNavEntry(
                s.RowCount > 0 ? $"{s.Name}  ({s.RowCount:N0} rows)" : s.Name, s.Name)).ToList()
            : [];
        var selected = -1;
        for (var index = 0; index < sheets.Count; index++)
        {
            if (!string.Equals(sheets[index].Name, sheet, StringComparison.OrdinalIgnoreCase))
                continue;

            selected = index;
            break;
        }

        return new OfficePanelContent
        {
            Html = BuildHtml(sheet, page, start, total, cancellation),
            Navigation = navigation,
            SelectedIndex = selected < 0 ? 0 : selected,
            ImageFolder = imageFolder,
        };
    }

    protected override void OnNavigationSelected(int index)
    {
        if (index < 0 || index >= _sheets.Count)
            return;

        _sheet = _sheets[index].Name;
        _start = 0;
        Render();
    }

    /// <summary>The page's own pager posts here: {"action":"rows","start":N}.</summary>
    protected override void OnWebMessage(string message)
    {
        if (string.IsNullOrWhiteSpace(message))
            return;

        try
        {
            using var document = JsonDocument.Parse(message);
            if (!document.RootElement.TryGetProperty("action", out var action) ||
                action.GetString() != "rows" ||
                !document.RootElement.TryGetProperty("start", out var startValue))
                return;

            var start = Math.Max(0, startValue.GetInt32());
            if (start == _start)
                return;

            _start = start;
            Render();
        }
        catch (Exception e)
        {
            Debug.WriteLine(e.Message);
        }
    }

    private static string BuildHtml(
        string sheet, SpreadsheetPage page, int start, int total, CancellationToken cancellation)
    {
        var sb = new StringBuilder();
        sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><style>");
        // v3.17.0: fixed light paper rendering - never theme-adapted.
        sb.Append(":root{--fg:#1A1A1A;--border:rgba(0,0,0,.12);--muted:#6B6B6B;" +
            "--head-bg:#F3F3F3;--alt-bg:rgba(0,0,0,.02);--error:#C42B1C;" +
            "--scroll-thumb:rgba(0,0,0,.28);--scroll-thumb-hover:rgba(0,0,0,.45)}");
        // v3.17.0 fix: opaque white surface - transparent WebView2 pages can
        // composite to black on some window setups.
        sb.Append("html,body{height:100%}body{margin:0;color:var(--fg);background:#FFFFFF;" +
            "font-family:'Segoe UI',Helvetica,Arial,sans-serif;display:flex;flex-direction:column}");
        sb.Append("::-webkit-scrollbar{width:8px;height:8px}");
        sb.Append("::-webkit-scrollbar-track{background:transparent}");
        sb.Append("::-webkit-scrollbar-thumb{background:var(--scroll-thumb);border-radius:4px}");
        sb.Append("::-webkit-scrollbar-thumb:hover{background:var(--scroll-thumb-hover)}");
        sb.Append("::-webkit-scrollbar-corner{background:transparent}");
        sb.Append(".head{flex:0 0 auto;padding:10px 16px 0;font-size:13px;color:var(--muted)}");
        sb.Append(".head b{color:var(--fg);font-weight:600}");
        sb.Append(".wrap{position:relative;padding:12px 16px;overflow:auto;flex:1 1 auto;" +
            "box-sizing:border-box}");
        sb.Append("table{border-collapse:collapse;table-layout:fixed;font-size:13px;min-width:100%}");
        sb.Append("th,td{border:1px solid var(--border);padding:5px 10px;white-space:nowrap}");
        sb.Append("tbody td{background:#FFFFFF}");
        sb.Append("table.no-grid tbody td{border-color:transparent}");
        sb.Append("td.wrap-text{white-space:pre-wrap;overflow-wrap:anywhere}");
        sb.Append("td.cell-center{text-align:center}td.cell-right{text-align:right;" +
            "font-variant-numeric:tabular-nums}");
        sb.Append("thead th{position:sticky;top:0;background:var(--head-bg);font-weight:600;z-index:5}");
        sb.Append("tbody tr:nth-child(even) td{background:var(--alt-bg)}");
        sb.Append(".formula{display:block;margin-top:3px;color:var(--muted);" +
            "font:11px/1.35 'Cascadia Mono','Consolas',monospace;white-space:normal;" +
            "max-width:420px;overflow-wrap:anywhere}");
        sb.Append(".rowno{position:sticky;left:0;background:var(--head-bg);color:var(--muted);" +
            "text-align:right;font-variant-numeric:tabular-nums;z-index:4}");
        sb.Append(".error{color:var(--error);padding:24px;font-size:14px}");
        sb.Append(".pager{flex:0 0 auto;display:flex;align-items:center;gap:6px;padding:8px 16px;" +
            "border-top:1px solid var(--border);font-size:12.5px;color:var(--muted);background:#FAFAFA}");
        sb.Append(".pager button{border:1px solid var(--border);background:#FFFFFF;color:var(--fg);" +
            "border-radius:4px;padding:3px 9px;font-size:12.5px;cursor:pointer}");
        sb.Append(".pager button:disabled{opacity:.4;cursor:default}");
        sb.Append(".pager input{width:88px;border:1px solid var(--border);border-radius:4px;" +
            "padding:3px 6px;font-size:12.5px;background:#FFFFFF;color:var(--fg)}");
        sb.Append(".sheet-objects{position:absolute;left:16px;top:12px;right:16px;bottom:12px;" +
            "pointer-events:none;z-index:4}");
        sb.Append(".sheet-object{position:absolute;border:1px solid var(--border);border-radius:8px;" +
            "background:#FFFFFF;overflow:hidden;pointer-events:auto;box-sizing:border-box;" +
            "box-shadow:0 2px 10px rgba(0,0,0,.12)}");
        sb.Append(".sheet-object-content{width:100%;height:100%;padding:0;background:#FFFFFF;" +
            "box-sizing:border-box;display:flex;align-items:center;justify-content:center;overflow:hidden}");
        sb.Append(".sheet-object-image-frame{position:relative;width:100%;height:100%;overflow:hidden}");
        sb.Append(".sheet-object-image{display:block;width:100%;height:100%;object-fit:contain;" +
            "max-width:none;max-height:none}");
        sb.Append(".sheet-object-text{width:100%;height:100%;padding:8px;box-sizing:border-box;" +
            "font-size:13px;line-height:1.45;white-space:pre-wrap;overflow-wrap:anywhere;overflow:auto}");
        sb.Append(".sheet-object-text p{margin:0 0 5px}.sheet-object-text p:last-child{margin-bottom:0}");
        sb.Append(".sheet-object .chart-svg{display:block;width:100%;height:100%;max-height:none}");
        sb.Append(".chart-grid{stroke:rgba(0,0,0,.10);stroke-width:1}");
        sb.Append(".chart-axis-line{stroke:rgba(0,0,0,.42);stroke-width:1.5}");
        sb.Append(".chart-secondary-axis-line{stroke:rgba(120,80,0,.55);stroke-width:1.5}");
        sb.Append(".chart-secondary-axis{fill:#8A6500}");
        sb.Append(".chart-axis{fill:#5F6368;font-size:15px;font-family:'Segoe UI',Arial,sans-serif}");
        sb.Append(".chart-secondary-axis.chart-axis{fill:#8A6500}");
        sb.Append(".chart-axis-title{fill:#3F3F3F;font-size:17px;font-weight:600;" +
            "font-family:'Segoe UI',Arial,sans-serif}");
        sb.Append(".chart-secondary-title{fill:#8A6500}");
        sb.Append(".chart-data{fill:#4B4B4B;font-size:14px;font-family:'Segoe UI',Arial,sans-serif}");
        sb.Append(".chart-data-inverse{fill:#FFFFFF;font-weight:600;" +
            "paint-order:stroke;stroke:rgba(0,0,0,.28);stroke-width:.7px}");
        sb.Append(".chart-pie-label{fill:#FFFFFF;font-size:16px;font-weight:600;" +
            "font-family:'Segoe UI',Arial,sans-serif;paint-order:stroke;stroke:rgba(0,0,0,.25);" +
            "stroke-width:.8px}");
        sb.Append(".chart-pie-label-outside{fill:#3F3F3F;stroke:#FFFFFF;stroke-width:2px}");
        sb.Append(".chart-radar-grid{stroke:rgba(0,0,0,.14);stroke-width:1}");
        sb.Append(".chart-radar-axis{stroke:rgba(0,0,0,.22);stroke-width:1}");
        sb.Append(".chart-trendline{opacity:.92}");
        sb.Append(".chart-title{fill:#242424;font-size:24px;font-weight:600;" +
            "font-family:'Segoe UI',Arial,sans-serif}");
        sb.Append(".chart-legend{fill:#444444;font-size:15px;" +
            "font-family:'Segoe UI',Arial,sans-serif}");
        sb.Append("</style></head><body>");

        var pageFirstRow = start + 1;
        var pageLastRow = start + WindowRows;
        var displayRows = page.Rows.ToList();
        var lastDrawingRow = page.Drawings
            .Where(drawing =>
                drawing.Placement.FromRow + 1 <= pageLastRow &&
                drawing.Placement.LastRow + 1 >= pageFirstRow)
            .Select(drawing => drawing.Placement.LastRow + 1)
            .DefaultIfEmpty(0)
            .Max();
        var lastDisplayRow = Math.Min(
            pageLastRow,
            Math.Max(start + page.Rows.Count, lastDrawingRow));
        var nextDisplayRow = displayRows.Count == 0
            ? pageFirstRow
            : Math.Max(pageFirstRow, displayRows[^1].Number + 1);
        while (nextDisplayRow <= lastDisplayRow)
        {
            if (!page.HiddenRows.Contains(nextDisplayRow))
                displayRows.Add(new SpreadsheetRow(nextDisplayRow, [], null));
            nextDisplayRow++;
        }

        var first = page.Rows.Count == 0 ? 0 : start + 1;
        var last = displayRows.Count == 0 ? start : displayRows[^1].Number;

        // v5.7.0: say what is on screen - the sheet, the range and the size of the file behind it.
        sb.Append("<div class=\"head\">");
        if (!string.IsNullOrEmpty(sheet))
            sb.Append("<b>").Append(WebUtility.HtmlEncode(sheet)).Append("</b>");
        if (total > 0)
        {
            sb.Append(" · rows ").Append(first.ToString("N0")).Append('–').Append(last.ToString("N0"))
              .Append(last > total ? " · " : " of ").Append(total.ToString("N0"));
            if (last > total)
                sb.Append(" populated rows");
        }
        else
            sb.Append(" · ").Append(page.Rows.Count.ToString("N0"))
              .Append(page.Rows.Count == 1 ? " row" : " rows");
        sb.Append("</div>");

        var visibleEndRow = displayRows.Count == 0 ? start : displayRows[^1].Number;
        var colCount = displayRows.Count == 0
            ? 0
            : displayRows.Max(r => r.Cells.Count == 0 ? 0 : r.Cells.Max(c => c.Column) + 1);
        foreach (var merged in page.MergedRanges)
        {
            if (merged.StartRow > visibleEndRow || merged.EndRow < start + 1)
                continue;

            colCount = Math.Max(colCount, Math.Min(MaxColumns, merged.EndColumn + 1));
        }
        foreach (var drawing in page.Drawings)
        {
            if (drawing.Placement.FromRow + 1 > visibleEndRow ||
                drawing.Placement.LastRow + 1 < start + 1)
                continue;

            colCount = Math.Max(
                colCount,
                Math.Min(MaxColumns, drawing.Placement.LastColumn + 1));
        }

        var visibleColumns = Enumerable.Range(0, colCount)
            .Where(column => !ColumnAt(page.Columns, column).Hidden)
            .ToList();
        var tableWidth = 52 + visibleColumns.Sum(
            column => ColumnAt(page.Columns, column).WidthPixels);
        var frozenColumnLefts = new Dictionary<int, double>();
        var frozenLeft = 52d;
        foreach (var column in visibleColumns.Where(column => column < page.FreezeColumns))
        {
            frozenColumnLefts[column] = frozenLeft;
            frozenLeft += ColumnAt(page.Columns, column).WidthPixels;
        }

        var frozenRowTops = new Dictionary<int, double>();
        var frozenTop = 31d;
        for (var row = 0; row < Math.Min(page.FreezeRows, displayRows.Count); row++)
        {
            frozenRowTops[row] = frozenTop;
            frozenTop += displayRows[row].HeightPixels ?? 31d;
        }

        sb.Append("<div class=\"wrap\">");
        sb.Append("<table");
        if (!page.ShowGridLines)
            sb.Append(" class=\"no-grid\"");
        sb.Append(" style=\"width:")
          .Append(tableWidth.ToString(CultureInfo.InvariantCulture))
          .Append("px;min-width:100%\"><colgroup><col style=\"width:52px\">");
        foreach (var column in visibleColumns)
        {
            sb.Append("<col style=\"width:")
              .Append(ColumnAt(page.Columns, column).WidthPixels.ToString(CultureInfo.InvariantCulture))
              .Append("px\">");
        }
        sb.Append("</colgroup><thead><tr><th class=\"rowno\"></th>");
        foreach (var c in visibleColumns)
        {
            sb.Append("<th");
            if (frozenColumnLefts.TryGetValue(c, out var left))
            {
                sb.Append(" style=\"left:")
                  .Append(left.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append("px;z-index:6\"");
            }
            sb.Append('>').Append(ColumnName(c)).Append("</th>");
        }
        sb.Append("</tr></thead><tbody>");

        var merges = IndexMerges(page, displayRows, visibleColumns, cancellation);
        for (var r = 0; r < displayRows.Count; r++)
        {
            cancellation.ThrowIfCancellationRequested();
            var row = displayRows[r];
            var cells = row.Cells.ToDictionary(cell => cell.Column);

            sb.Append("<tr");
            if (row.HeightPixels is > 0)
            {
                sb.Append(" style=\"height:")
                  .Append(row.HeightPixels.Value.ToString("0.#", CultureInfo.InvariantCulture))
                  .Append("px\"");
            }
            sb.Append("><td class=\"rowno\"");
            var rowNumberStyles = new List<string>(2);
            if (frozenRowTops.TryGetValue(r, out var rowTop))
                rowNumberStyles.Add(
                    $"top:{rowTop.ToString("0.#", CultureInfo.InvariantCulture)}px;z-index:7");
            AppendInlineStyle(sb, rowNumberStyles);
            sb.Append('>').Append(row.Number.ToString("N0")).Append("</td>");
            for (int columnIndex = 0; columnIndex < visibleColumns.Count; columnIndex++)
            {
                var column = visibleColumns[columnIndex];
                var merged = merges?[r, columnIndex];
                if (merged != null && (merged.StartRow != r || merged.StartColumn != columnIndex))
                    continue;

                cells.TryGetValue(column, out var cell);
                var colspan = merged == null ? 1 : merged.EndColumn - columnIndex + 1;
                var rowspan = merged == null ? 1 : merged.EndRow - r + 1;

                sb.Append("<td");
                if (colspan > 1)
                    sb.Append(" colspan=\"").Append(colspan).Append('"');
                if (rowspan > 1)
                    sb.Append(" rowspan=\"").Append(rowspan).Append('"');
                if (!string.IsNullOrWhiteSpace(cell?.Formula))
                    sb.Append(" title=\"Formula: ")
                      .Append(WebUtility.HtmlEncode(DisplayFormula(cell.Formula)))
                      .Append('"');

                var classes = new List<string>(2);
                if (cell?.WrapText == true)
                    classes.Add("wrap-text");
                var alignment = cell?.HorizontalAlignment;
                if (string.Equals(alignment, "center", StringComparison.OrdinalIgnoreCase))
                    classes.Add("cell-center");
                else if (string.Equals(alignment, "right", StringComparison.OrdinalIgnoreCase) ||
                         (cell?.IsNumeric == true &&
                          !string.Equals(alignment, "left", StringComparison.OrdinalIgnoreCase)))
                    classes.Add("cell-right");
                if (classes.Count > 0)
                    sb.Append(" class=\"").Append(string.Join(' ', classes)).Append('"');

                var inlineStyles = new List<string>(4);
                if (frozenColumnLefts.TryGetValue(column, out var cellLeft))
                {
                    inlineStyles.Add("position:sticky");
                    inlineStyles.Add($"left:{cellLeft.ToString("0.#", CultureInfo.InvariantCulture)}px");
                }
                if (frozenRowTops.TryGetValue(r, out var cellTop))
                {
                    inlineStyles.Add("position:sticky");
                    inlineStyles.Add($"top:{cellTop.ToString("0.#", CultureInfo.InvariantCulture)}px");
                }
                if (frozenColumnLefts.ContainsKey(column) &&
                    frozenRowTops.ContainsKey(r))
                    inlineStyles.Add("z-index:6");
                else if (frozenColumnLefts.ContainsKey(column) ||
                         frozenRowTops.ContainsKey(r))
                    inlineStyles.Add("z-index:3");
                if (!string.IsNullOrWhiteSpace(cell?.StyleCss))
                    inlineStyles.Add(cell.StyleCss);
                AppendInlineStyle(sb, inlineStyles);

                sb.Append('>');
                sb.Append(cell?.Text ?? string.Empty);
                if (!string.IsNullOrWhiteSpace(cell?.Formula))
                {
                    sb.Append("<span class=\"formula\">")
                      .Append(WebUtility.HtmlEncode(DisplayFormula(cell.Formula)))
                      .Append("</span>");
                }
                sb.Append("</td>");
            }
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");

        if (page.Drawings.Count > 0)
        {
            double ColumnLeft(int column, double offset)
            {
                var left = 52d + visibleColumns
                    .Where(candidate => candidate < column)
                    .Sum(candidate => ColumnAt(page.Columns, candidate).WidthPixels);
                return left + offset;
            }

            double RowTop(int row, double offset)
            {
                var top = 31d;
                var rowNumber = row + 1;
                foreach (var displayed in displayRows)
                {
                    if (displayed.Number >= rowNumber)
                        break;
                    top += displayed.HeightPixels ?? 31d;
                }

                return top + offset;
            }

            sb.Append("<div class=\"sheet-objects\">");
            foreach (var drawing in page.Drawings)
            {
                var placement = drawing.Placement;
                if (placement.FromRow + 1 > visibleEndRow ||
                    placement.LastRow + 1 < start + 1)
                    continue;

                var left = ColumnLeft(placement.FromColumn, placement.FromColumnOffset);
                var top = RowTop(placement.FromRow, placement.FromRowOffset);
                var width = placement.Width;
                var height = placement.Height;
                if (placement.ToColumn is { } toColumn && placement.ToRow is { } toRow)
                {
                    width = ColumnLeft(toColumn, placement.ToColumnOffset) - left;
                    height = RowTop(toRow, placement.ToRowOffset) - top;
                }
                else if (placement.ToColumn is { } onlyColumn)
                {
                    width = ColumnLeft(onlyColumn, placement.ToColumnOffset) - left;
                }
                else if (placement.ToRow is { } onlyRow)
                {
                    height = RowTop(onlyRow, placement.ToRowOffset) - top;
                }

                sb.Append(ObjectCardHtml(
                    drawing,
                    left,
                    top,
                    width > 0d ? Math.Max(32d, width) : 240d,
                    height > 0d ? Math.Max(24d, height) : 160d));
            }
            sb.Append("</div>");
        }

        sb.Append("</div>");

        AppendPager(sb, start, page.Rows.Count, total);
        sb.Append("</body></html>");
        return sb.ToString();
    }

    private static string ObjectCardHtml(
        SheetDrawing drawing,
        double left,
        double top,
        double width,
        double height)
        => $"<section class=\"sheet-object\" data-sheet-object=\"{drawing.Kind}\" " +
           $"data-anchor-row=\"{drawing.Placement.FromRow + 1}\" " +
           $"data-anchor-column=\"{drawing.Placement.FromColumn}\" " +
           $"data-z-order=\"{drawing.ZOrder}\" " +
           $"title=\"{WebUtility.HtmlEncode(drawing.Caption)}\" " +
           $"style=\"left:{left:0.#}px;top:{top:0.#}px;" +
           $"width:{width:0.#}px;height:{height:0.#}px;" +
           $"z-index:{4 + drawing.ZOrder};" +
           $"{(string.IsNullOrWhiteSpace(drawing.Transform) ? string.Empty : $"transform:{drawing.Transform};")}" +
           $"{(string.IsNullOrWhiteSpace(drawing.StyleCss) ? string.Empty : $"{drawing.StyleCss};")}" +
           $"transform-origin:center center\">" +
           $"<div class=\"sheet-object-content\">{drawing.Content}</div></section>";

    private static ColumnLayout ColumnAt(IReadOnlyList<ColumnLayout> columns, int index)
        => index >= 0 && index < columns.Count ? columns[index] : new ColumnLayout(96, false, -1);

    private static void AppendInlineStyle(StringBuilder sb, IReadOnlyList<string> declarations)
    {
        if (declarations.Count == 0)
            return;

        sb.Append(" style=\"")
          .Append(WebUtility.HtmlEncode(string.Join(';', declarations)))
          .Append('"');
    }

    private static string DisplayFormula(string formula)
        => formula.StartsWith("=", StringComparison.Ordinal) ? formula : "=" + formula;

    /// <summary>
    /// v5.7.0: the pager talks to the panel over WebView2's own message channel; the panel answers by
    /// rendering the window that was asked for.
    /// </summary>
    private static void AppendPager(StringBuilder sb, int start, int count, int total)
    {
        var step = WindowRows;
        var lastStart = total > 0 ? Math.Max(0, ((total - 1) / step) * step) : 0;
        var previous = Math.Max(0, start - step);
        var next = total > 0 ? Math.Min(lastStart, start + step) : start + step;

        sb.Append("<div class=\"pager\">");
        sb.Append($"<button onclick=\"go(0)\" {(start <= 0 ? "disabled" : string.Empty)}>|&lt;</button>");
        sb.Append($"<button onclick=\"go({previous})\" {(start <= 0 ? "disabled" : string.Empty)}>&lt;</button>");
        sb.Append($"<button onclick=\"go({next})\" {(total > 0 && next <= start ? "disabled" : string.Empty)}>&gt;</button>");
        if (total > 0)
            sb.Append($"<button onclick=\"go({lastStart})\" {(start >= lastStart ? "disabled" : string.Empty)}>&gt;|</button>");
        sb.Append("<span>go to row</span><input id=\"rowno\" type=\"number\" min=\"1\" " +
            (total > 0 ? $"max=\"{total}\"" : string.Empty) + ">");
        sb.Append("<button onclick=\"goTo()\">Go</button>");
        sb.Append("</div>");

        sb.Append("<script>");
        sb.Append($"var _step={step};");
        sb.Append("function send(start){chrome.webview.postMessage(JSON.stringify({action:'rows',start:start}));}");
        sb.Append($"function go(start){{if(start<0)start=0;send(start);}}");
        sb.Append("function goTo(){var v=parseInt(document.getElementById('rowno').value,10);" +
            "if(isNaN(v)||v<1)return;send(Math.floor((v-1)/_step)*_step);}");
        sb.Append("document.getElementById('rowno').addEventListener('keydown',e=>{if(e.key==='Enter')goTo();});");
        sb.Append("</script>");
    }

    private static SpreadsheetPage ReadRows(
        string path,
        string sheet,
        int start,
        string imageFolder,
        string imageHost,
        CancellationToken cancellation,
        out Exception error)
    {
        error = null;
        try
        {
            var metadata = ReadSheetMetadata(
                path,
                sheet,
                start + 1,
                start + WindowRows,
                imageFolder,
                imageHost,
                cancellation);
            cancellation.ThrowIfCancellationRequested();
            var result = new List<SpreadsheetRow>();
            var formulasByRow = metadata.Formulas.ToLookup(pair => pair.Key.Row);
            var query = string.IsNullOrEmpty(sheet)
                ? MiniExcel.Query(path, useHeaderRow: false)
                : MiniExcel.Query(path, useHeaderRow: false, sheetName: sheet);

            var offset = 0;
            var skipped = 0;
            foreach (var row in query.Take((int)Math.Min(int.MaxValue, (long)start + WindowRows)))
            {
                cancellation.ThrowIfCancellationRequested();
                if (skipped++ < start)
                    continue;
                var rowNumber = start + offset + 1;
                if (metadata.HiddenRows.Contains(rowNumber))
                {
                    offset++;
                    continue;
                }

                var cells = new SortedDictionary<int, SpreadsheetCell>();
                var nextColumn = 0;
                foreach (var kv in row)
                {
                    var key = Convert.ToString((object)kv.Key);
                    var column = TryGetColumnIndex(key, out int parsedColumn)
                        ? parsedColumn
                        : nextColumn;
                    nextColumn = Math.Max(nextColumn, column + 1);

                    if (column < 0 || column >= MaxColumns)
                        continue;

                    metadata.Formulas.TryGetValue(
                        (rowNumber, column),
                        out var formula);
                    var format = metadata.CellFormats.TryGetValue(
                        (rowNumber, column),
                        out var cellFormat)
                        ? cellFormat
                        : CellFormat.Default;
                    cells[column] = new SpreadsheetCell(
                        column,
                        FormatCellValue(kv.Value, format),
                        formula,
                        format.WrapText,
                        format.HorizontalAlignment,
                        IsNumericValue(kv.Value),
                        format.StyleCss);
                }

                foreach (var formula in formulasByRow[rowNumber])
                {
                    if (formula.Key.Column < 0 ||
                        formula.Key.Column >= MaxColumns ||
                        cells.ContainsKey(formula.Key.Column))
                        continue;

                    var format = metadata.CellFormats.TryGetValue(
                        formula.Key,
                        out var cellFormat)
                        ? cellFormat
                        : CellFormat.Default;
                    cells[formula.Key.Column] = new SpreadsheetCell(
                        formula.Key.Column,
                        string.Empty,
                        formula.Value,
                        format.WrapText,
                        format.HorizontalAlignment,
                        false,
                        format.StyleCss);
                }

                metadata.RowHeights.TryGetValue(rowNumber, out var rowHeight);
                result.Add(new SpreadsheetRow(
                    rowNumber,
                    cells.Values.ToList(),
                    rowHeight > 0 ? rowHeight : null));
                offset++;
            }

            return new SpreadsheetPage(
                result,
                metadata.MergedRanges,
                metadata.Columns,
                metadata.HiddenRows,
                metadata.FreezeRows,
                metadata.FreezeColumns,
                metadata.ShowGridLines,
                metadata.Drawings);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Debug.WriteLine(e);
            error = e;
            return null;
        }
    }

    internal static string FormatCellValue(object value)
        => FormatCellValue(value, CellFormat.Default);

    internal static string FormatCellValue(
        object value,
        int numberFormatId,
        string formatCode = null)
        => FormatCellValue(
            value,
            new CellFormat(numberFormatId, formatCode, false, null));

    private static string FormatCellValue(object value, CellFormat format)
    {
        if (value is null)
            return string.Empty;

        var text = value switch
        {
            DateTime date when date.TimeOfDay == TimeSpan.Zero => date.ToString("yyyy-MM-dd"),
            DateTime date => date.ToString("yyyy-MM-dd HH:mm:ss"),
            DateTimeOffset date when date.TimeOfDay == TimeSpan.Zero => date.ToString("yyyy-MM-dd"),
            DateTimeOffset date => date.ToString("yyyy-MM-dd HH:mm:ss"),
            bool flag => flag ? "TRUE" : "FALSE",
            _ when TryGetNumber(value, out var number) =>
                FormatNumber(number, format),
            _ => value.ToString(),
        };

        return WebUtility.HtmlEncode(text ?? string.Empty);
    }

    private static string FormatNumber(decimal number, CellFormat format)
    {
        var code = !string.IsNullOrWhiteSpace(format.FormatCode)
            ? format.FormatCode
            : BuiltInNumberFormat(format.NumberFormatId);

        if (string.IsNullOrWhiteSpace(code) ||
            string.Equals(code.Trim(), "General", StringComparison.OrdinalIgnoreCase))
            return number.ToString(CultureInfo.CurrentCulture);

        var section = code.Split(';')[0];
        var percent = section.Contains('%');
        var scientific = Regex.IsMatch(section, "E[+-]", RegexOptions.IgnoreCase);
        var grouped = Regex.IsMatch(section, "[0#],");
        var decimalPoint = section.LastIndexOf('.');
        var decimals = 0;
        if (decimalPoint >= 0)
        {
            for (var index = decimalPoint + 1;
                 index < section.Length && section[index] == '0';
                 index++)
                decimals++;
        }

        var currency = Regex.Match(
            section,
            @"\[\$(?<symbol>[^\-\]]+)",
            RegexOptions.CultureInvariant);
        if (!currency.Success)
            currency = Regex.Match(section, @"(?<symbol>[¥￥€£$])", RegexOptions.CultureInvariant);

        var negative = number < 0;
        var magnitude = Math.Abs(number);
        if (percent)
            magnitude *= 100;

        var numberFormat = scientific
            ? $"0.{new string('0', Math.Max(1, decimals))}E+00"
            : grouped
                ? $"N{decimals}"
                : $"F{decimals}";
        var formatted = magnitude.ToString(numberFormat, CultureInfo.CurrentCulture);
        var sign = negative ? "-" : string.Empty;
        var prefix = currency.Success
            ? currency.Groups["symbol"].Value
            : string.Empty;
        var suffix = percent ? "%" : string.Empty;
        return sign + prefix + formatted + suffix;
    }

    private static string BuiltInNumberFormat(int numberFormatId)
        => numberFormatId switch
        {
            1 => "0",
            2 => "0.00",
            3 => "#,##0",
            4 => "#,##0.00",
            5 or 6 => "$#,##0",
            7 or 8 => "$#,##0.00",
            9 => "0%",
            10 => "0.00%",
            11 => "0.00E+00",
            37 or 38 => "#,##0",
            39 or 40 => "#,##0.00",
            41 or 42 => "$#,##0",
            43 or 44 => "$#,##0.00",
            _ => null,
        };

    private static bool IsNumericValue(object value)
        => value is byte or short or int or long or float or double or decimal ||
           TryGetNumber(value, out _);

    private static bool TryGetNumber(object value, out decimal number)
    {
        number = 0;
        if (value is not (byte or short or int or long or float or double or decimal))
            return false;

        try
        {
            number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the worksheet metadata MiniExcel does not expose in its dynamic
    /// row API: merged ranges and formula text. Only cells on the visible row
    /// window are materialised, keeping large workbooks stream-friendly.
    /// </summary>
    private static SheetMetadata ReadSheetMetadata(
        string path,
        string sheet,
        int firstRow,
        int lastRow,
        string imageFolder,
        string imageHost,
        CancellationToken cancellation)
    {
        var merged = new List<MergedRange>();
        var formulas = new Dictionary<(int Row, int Column), string>();
        var columns = CreateDefaultColumns().ToArray();
        var cellFormats = new Dictionary<(int Row, int Column), CellFormat>();
        var rowHeights = new Dictionary<int, double>();
        var rowStyles = new Dictionary<int, int>();
        var hiddenRows = new HashSet<int>();
        var freezeRows = 0;
        var freezeColumns = 0;
        var showGridLines = true;
        var drawings = new List<SheetDrawing>();

        try
        {
            using var archive = ZipFile.OpenRead(path);
            var sheetPath = ResolveSheetPath(archive, sheet);
            if (sheetPath is null)
                return CreateMetadata();

            var entry = archive.GetEntry(sheetPath);
            if (entry is null)
                return CreateMetadata();

            var styles = ReadStyles(archive);

            var settings = new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                IgnoreComments = true,
                IgnoreWhitespace = true,
            };

            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, settings);
            while (reader.Read())
            {
                cancellation.ThrowIfCancellationRequested();
                if (reader.NodeType != XmlNodeType.Element)
                    continue;

                if (reader.LocalName == "col")
                {
                    ReadColumnLayout(reader, columns);
                    continue;
                }

                if (reader.LocalName == "sheetView" &&
                    reader.GetAttribute("showGridLines") is { } showGridLinesValue)
                {
                    showGridLines = !string.Equals(
                        showGridLinesValue,
                        "0",
                        StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(
                            showGridLinesValue,
                            "false",
                            StringComparison.OrdinalIgnoreCase);
                    continue;
                }

                if (reader.LocalName == "pane")
                {
                    freezeColumns = Math.Clamp(
                        ParseInteger(reader.GetAttribute("xSplit"), 0),
                        0,
                        MaxColumns);
                    freezeRows = Math.Max(0, ParseInteger(reader.GetAttribute("ySplit"), 0));
                    continue;
                }

                if (reader.LocalName == "mergeCell")
                {
                    var reference = reader.GetAttribute("ref");
                    if (TryParseRange(reference, out var range) &&
                        range.StartRow <= lastRow && range.EndRow >= firstRow &&
                        range.StartColumn < MaxColumns)
                        merged.Add(range);
                    continue;
                }

                if (reader.LocalName == "row")
                {
                    if (int.TryParse(reader.GetAttribute("r"), out var rowNumber) &&
                        rowNumber >= firstRow &&
                        rowNumber <= lastRow)
                    {
                        var rowStyle = ParseInteger(reader.GetAttribute("s"), -1);
                        if (rowStyle >= 0)
                            rowStyles[rowNumber] = rowStyle;
                        if (ParseBoolean(reader.GetAttribute("hidden")))
                            hiddenRows.Add(rowNumber);
                    }

                    if (rowNumber >= firstRow &&
                        rowNumber <= lastRow &&
                        double.TryParse(
                            reader.GetAttribute("ht"),
                            NumberStyles.Float,
                            CultureInfo.InvariantCulture,
                            out var heightPoints))
                    {
                        rowHeights[rowNumber] = Math.Clamp(
                            heightPoints * 96d / 72d,
                            16d,
                            420d);
                    }
                    continue;
                }

                if (reader.LocalName != "c" || reader.IsEmptyElement)
                    continue;

                if (!TryParseCellReference(
                        reader.GetAttribute("r"),
                        out var row,
                        out var column) ||
                    row < firstRow ||
                    row > lastRow ||
                    column >= MaxColumns)
                    continue;

                var styleIndex = ParseInteger(reader.GetAttribute("s"), -1);
                if (styleIndex < 0 && rowStyles.TryGetValue(row, out var inheritedRowStyle))
                    styleIndex = inheritedRowStyle;
                if (styleIndex < 0)
                    styleIndex = columns[column].StyleIndex;

                var format = styles.TryGetValue(
                    styleIndex,
                    out var style)
                    ? style
                    : CellFormat.Default;
                cellFormats[(row, column)] = format;

                using var subtree = reader.ReadSubtree();
                var element = XElement.Load(subtree);
                var formula = element.Elements()
                    .FirstOrDefault(child => child.Name.LocalName == "f");
                if (formula is null)
                    continue;

                var text = formula.Value.Trim();
                if (string.IsNullOrEmpty(text))
                {
                    text = (string)formula.Attribute("t") == "shared"
                        ? "[shared formula]"
                        : "[formula]";
                }

                formulas[(row, column)] = text;
            }

            drawings.AddRange(ReadDrawingObjects(
                archive,
                sheetPath,
                imageFolder,
                imageHost,
                firstRow,
                lastRow));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Metadata is an enhancement. MiniExcel remains the source of
            // truth for the cell values, so a malformed optional part should
            // not turn an otherwise readable sheet into a failure page.
            Debug.WriteLine($"[SpreadsheetPanel] worksheet metadata: {e.Message}");
        }

        return CreateMetadata();

        SheetMetadata CreateMetadata()
            => new(
                merged,
                formulas,
                columns,
                cellFormats,
                rowHeights,
                rowStyles,
                hiddenRows,
                freezeRows,
                freezeColumns,
                showGridLines,
                drawings);
    }

    private static IReadOnlyList<SheetDrawing> ReadDrawingObjects(
        ZipArchive archive,
        string sheetPath,
        string imageFolder,
        string imageHost,
        int firstVisibleRow,
        int lastVisibleRow)
    {
        if (string.IsNullOrWhiteSpace(imageHost))
            imageHost = "office-preview.local";

        var objects = new List<SheetDrawing>();
        try
        {
            var sheetRelationships = ReadPartRelationships(archive, sheetPath);
            var drawingRelationshipsToRead = sheetRelationships.Values
                .Where(relationship =>
                    relationship.Type.EndsWith("/drawing", StringComparison.OrdinalIgnoreCase))
                .ToArray();
            var imageIndex = 0;
            foreach (var sheetRelationship in drawingRelationshipsToRead)
            {
                var drawingEntry = archive.GetEntry(sheetRelationship.PartPath);
                if (drawingEntry is null)
                    continue;

                XDocument drawing;
                using (var stream = drawingEntry.Open())
                    drawing = XDocument.Load(stream);
                if (drawing.Root is null)
                    continue;

                var drawingRelationships = ReadPartRelationships(
                    archive,
                    sheetRelationship.PartPath);
                foreach (var anchor in drawing.Root.Elements().Where(element =>
                    element.Name.Namespace == Xdr &&
                    element.Name.LocalName.EndsWith("Anchor", StringComparison.Ordinal)))
                {
                    var placement = DrawingPlacementOf(anchor);
                    if (placement is null ||
                        placement.LastRow + 1 < firstVisibleRow ||
                        placement.FromRow + 1 > lastVisibleRow)
                        continue;

                    foreach (var child in anchor.Elements().Where(element =>
                        element.Name.LocalName is "pic" or "graphicFrame" or "sp"))
                    {
                        if (DrawingObjectHidden(child))
                            continue;

                        var caption = DrawingCaption(child);
                        var transform = DrawingTransform(child);
                        var objectStyle = DrawingStyleCss(child);
                        if (child.Name.LocalName == "pic")
                        {
                            var embed = (string)child.Descendants(A + "blip")
                                .FirstOrDefault()?.Attribute(R + "embed");
                            if (string.IsNullOrEmpty(embed) ||
                                !drawingRelationships.TryGetValue(embed, out var relationship) ||
                                string.IsNullOrEmpty(imageFolder))
                                continue;

                            var imageEntry = archive.GetEntry(relationship.PartPath);
                            var bytes = OfficeImageStore.ReadEntryBytes(imageEntry);
                            var name = OfficeImageStore.Save(
                                imageFolder,
                                bytes,
                                960d,
                                $"sheet-image-{imageIndex++}");
                            if (name is null)
                                continue;

                            var cropStyle = DrawingCropCss(child);
                            objects.Add(new SheetDrawing(
                                "image",
                                string.IsNullOrWhiteSpace(caption) ? "Image" : caption,
                                $"<div class=\"sheet-object-image-frame\"><img " +
                                $"class=\"sheet-object-image\" " +
                                $"src=\"https://{imageHost}/{WebUtility.HtmlEncode(name)}\" " +
                                $"alt=\"\"{(string.IsNullOrWhiteSpace(cropStyle)
                                    ? string.Empty
                                    : $" style=\"{cropStyle}\"")}></div>",
                                placement,
                                transform,
                                objects.Count,
                                objectStyle));
                            continue;
                        }

                        if (child.Name.LocalName == "graphicFrame")
                        {
                            var chartId = (string)child.Descendants(C + "chart")
                                .FirstOrDefault()?.Attribute(R + "id");
                            if (string.IsNullOrEmpty(chartId) ||
                                !drawingRelationships.TryGetValue(chartId, out var relationship))
                                continue;

                            var chartEntry = archive.GetEntry(relationship.PartPath);
                            if (chartEntry is null)
                                continue;

                            XDocument chart;
                            using (var stream = chartEntry.Open())
                                chart = XDocument.Load(stream);
                            var svg = OfficeChartRenderer.Render(chart);
                            if (svg.Length > 0)
                                objects.Add(new SheetDrawing(
                                    "chart",
                                    string.IsNullOrWhiteSpace(caption) ? "Chart" : caption,
                                    svg,
                                    placement,
                                    transform,
                                    objects.Count,
                                    objectStyle));
                            continue;
                        }

                        var text = DrawingTextHtml(child);
                        if (text.Length > 0)
                            objects.Add(new SheetDrawing(
                                "text",
                                string.IsNullOrWhiteSpace(caption) ? "Text box" : caption,
                                $"<div class=\"sheet-object-text\">{text}</div>",
                                placement,
                                transform,
                                objects.Count,
                                objectStyle));
                    }
                }
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[SpreadsheetPanel] drawing objects: {e.Message}");
        }

        return objects;
    }

    private static DrawingPlacement DrawingPlacementOf(XElement anchor)
    {
        var from = anchor.Element(Xdr + "from");
        var to = anchor.Element(Xdr + "to");
        var position = anchor.Element(Xdr + "pos");
        var extent = anchor.Element(Xdr + "ext");
        var fromColumn = ParseInteger((string)from?.Element(Xdr + "col"), 0);
        var fromRow = ParseInteger((string)from?.Element(Xdr + "row"), 0);
        var fromColumnOffset = EmuToPixels((string)from?.Element(Xdr + "colOff"));
        var fromRowOffset = EmuToPixels((string)from?.Element(Xdr + "rowOff"));
        if (from is null && position is not null)
        {
            fromColumnOffset = EmuToPixels((string)position.Attribute("x"));
            fromRowOffset = EmuToPixels((string)position.Attribute("y"));
        }

        int? toColumn = null;
        int? toRow = null;
        var toColumnOffset = 0d;
        var toRowOffset = 0d;
        if (to is not null)
        {
            toColumn = ParseInteger((string)to.Element(Xdr + "col"), fromColumn);
            toRow = ParseInteger((string)to.Element(Xdr + "row"), fromRow);
            toColumnOffset = EmuToPixels((string)to.Element(Xdr + "colOff"));
            toRowOffset = EmuToPixels((string)to.Element(Xdr + "rowOff"));
        }

        var width = extent is null
            ? 0d
            : EmuToPixels((string)extent.Attribute("cx"));
        var height = extent is null
            ? 0d
            : EmuToPixels((string)extent.Attribute("cy"));
        if (from is null && to is null && width <= 0d && height <= 0d)
            return null;

        return new DrawingPlacement(
            Math.Max(0, fromColumn),
            Math.Max(0d, fromColumnOffset),
            Math.Max(0, fromRow),
            Math.Max(0d, fromRowOffset),
            toColumn is null ? null : Math.Max(0, toColumn.Value),
            Math.Max(0d, toColumnOffset),
            toRow is null ? null : Math.Max(0, toRow.Value),
            Math.Max(0d, toRowOffset),
            Math.Max(0d, width),
            Math.Max(0d, height));
    }

    private static string DrawingCropCss(XElement drawingObject)
    {
        var source = drawingObject.Descendants(A + "srcRect").FirstOrDefault();
        if (source is null)
            return null;

        var left = Math.Clamp(ParseDouble(source.Attribute("l"), 0d) / 100000d, 0d, 0.95d);
        var top = Math.Clamp(ParseDouble(source.Attribute("t"), 0d) / 100000d, 0d, 0.95d);
        var right = Math.Clamp(ParseDouble(source.Attribute("r"), 0d) / 100000d, 0d, 0.95d);
        var bottom = Math.Clamp(ParseDouble(source.Attribute("b"), 0d) / 100000d, 0d, 0.95d);
        var visibleWidth = 1d - left - right;
        var visibleHeight = 1d - top - bottom;
        if (visibleWidth <= 0.01d || visibleHeight <= 0.01d ||
            left + top + right + bottom < 0.0001d)
            return null;

        return "position:absolute;" +
            $"left:{(-left / visibleWidth * 100d).ToString("0.###", CultureInfo.InvariantCulture)}%;" +
            $"top:{(-top / visibleHeight * 100d).ToString("0.###", CultureInfo.InvariantCulture)}%;" +
            $"width:{(100d / visibleWidth).ToString("0.###", CultureInfo.InvariantCulture)}%;" +
            $"height:{(100d / visibleHeight).ToString("0.###", CultureInfo.InvariantCulture)}%;" +
            "object-fit:fill;";
    }

    private static string DrawingStyleCss(XElement drawingObject)
    {
        var properties = drawingObject.Element(Xdr + "spPr");
        if (properties is null)
            return null;

        var css = new List<string>(4);
        var fill = properties.Element(A + "solidFill");
        if (fill is not null)
        {
            var colour = DrawingColour(fill);
            if (colour is not null)
                css.Add($"background:{colour}");
        }
        else if (properties.Element(A + "noFill") is not null)
        {
            css.Add("background:transparent");
        }

        var outline = properties.Element(A + "ln");
        if (outline is not null)
        {
            if (outline.Element(A + "noFill") is not null ||
                string.Equals((string)outline.Element(A + "noFill"), "1", StringComparison.Ordinal))
            {
                css.Add("border:none");
            }
            else
            {
                var width = Math.Clamp(
                    EmuToPixels((string)outline.Attribute("w")),
                    1d,
                    12d);
                var colour = DrawingColour(outline.Element(A + "solidFill")) ?? "#A5A5A5";
                var dash = (string)outline.Element(A + "prstDash")?.Attribute("val") switch
                {
                    "dash" or "lgDash" or "sysDash" => "dashed",
                    "dot" or "sysDot" => "dotted",
                    "dashDot" or "lgDashDot" or "lgDashDotDot" => "dashed",
                    _ => "solid",
                };
                css.Add($"border:{width.ToString("0.#", CultureInfo.InvariantCulture)}px {dash} {colour}");
            }
        }

        var shadow = properties.Descendants(A + "outerShdw").FirstOrDefault();
        if (shadow is not null)
        {
            var distance = EmuToPixels((string)shadow.Attribute("dist"));
            var blur = EmuToPixels((string)shadow.Attribute("blurRad"));
            var direction = ParseDouble(shadow.Attribute("dir"), 0d) / 60000d * Math.PI / 180d;
            var offsetX = distance * Math.Cos(direction);
            var offsetY = distance * Math.Sin(direction);
            var colour = DrawingColour(shadow) ?? "rgba(0,0,0,.28)";
            css.Add(
                $"box-shadow:{offsetX.ToString("0.#", CultureInfo.InvariantCulture)}px " +
                $"{offsetY.ToString("0.#", CultureInfo.InvariantCulture)}px " +
                $"{blur.ToString("0.#", CultureInfo.InvariantCulture)}px {colour}");
        }

        return css.Count == 0 ? null : string.Join(';', css);
    }

    private static string DrawingTextHtml(XElement drawingObject)
    {
        var paragraphs = drawingObject.Descendants(A + "p").ToArray();
        if (paragraphs.Length == 0)
            return string.Empty;

        var sb = new StringBuilder();
        foreach (var paragraph in paragraphs)
        {
            var paragraphCss = new List<string>(3);
            var alignment = (string)paragraph.Element(A + "pPr")?.Attribute("algn");
            if (!string.IsNullOrWhiteSpace(alignment))
            {
                paragraphCss.Add("text-align:" + alignment switch
                {
                    "ctr" => "center",
                    "r" => "right",
                    "just" or "dist" => "justify",
                    _ => "left",
                });
            }

            sb.Append("<p");
            AppendInlineStyle(sb, paragraphCss);
            sb.Append('>');
            var hasText = false;
            foreach (var run in paragraph.Elements())
            {
                if (run.Name == A + "br")
                {
                    sb.Append("<br>");
                    continue;
                }

                if (run.Name != A + "r" && run.Name != A + "fld")
                    continue;

                var text = string.Concat(run.Descendants(A + "t").Select(value => value.Value));
                if (text.Length == 0)
                    continue;

                var runCss = DrawingRunCss(run.Element(A + "rPr"));
                sb.Append("<span");
                AppendInlineStyle(sb, runCss);
                sb.Append('>').Append(WebUtility.HtmlEncode(text)).Append("</span>");
                hasText = true;
            }

            if (!hasText)
                sb.Append("&nbsp;");
            sb.Append("</p>");
        }

        return sb.ToString();
    }

    private static IReadOnlyList<string> DrawingRunCss(XElement runProperties)
    {
        if (runProperties is null)
            return [];

        var css = new List<string>(6);
        if (ParseBoolean((string)runProperties.Attribute("b")))
            css.Add("font-weight:700");
        if (ParseBoolean((string)runProperties.Attribute("i")))
            css.Add("font-style:italic");
        if (runProperties.Attribute("u") is not null &&
            !string.Equals((string)runProperties.Attribute("u"), "none", StringComparison.OrdinalIgnoreCase))
            css.Add("text-decoration:underline");

        var fontSize = ParseDouble(runProperties.Attribute("sz"), 0d) / 100d;
        if (fontSize > 0d)
        {
            css.Add(
                "font-size:" +
                (fontSize * 96d / 72d).ToString("0.#", CultureInfo.InvariantCulture) +
                "px");
        }

        var colour = DrawingColour(runProperties.Element(A + "solidFill"));
        if (colour is not null)
            css.Add($"color:{colour}");

        var typeface = (string)runProperties.Element(A + "latin")?.Attribute("typeface");
        if (!string.IsNullOrWhiteSpace(typeface))
        {
            var safe = Regex.Replace(typeface, @"[^\p{L}\p{N} _-]", string.Empty);
            if (!string.IsNullOrWhiteSpace(safe))
                css.Add($"font-family:'{safe.Trim()}'");
        }

        return css;
    }

    private static string DrawingColour(XElement paint)
    {
        if (paint is null)
            return null;

        var colour = paint.Descendants().FirstOrDefault(element =>
            element.Name.LocalName is "srgbClr" or "sysClr");
        var value = (string)colour?.Attribute("val") ?? (string)colour?.Attribute("lastClr");
        if (string.IsNullOrWhiteSpace(value))
            return null;

        var hex = Regex.IsMatch(value, "^[0-9A-Fa-f]{6}$") ? value.ToUpperInvariant() : null;
        if (hex is null)
            return null;

        var alphaElement = colour.Elements(A + "alpha").FirstOrDefault();
        var alpha = Math.Clamp(
            ParseDouble(alphaElement?.Attribute("val"), 100000d) / 100000d,
            0d,
            1d);
        if (alpha >= 0.999d)
            return "#" + hex;

        var red = Convert.ToInt32(hex[..2], 16);
        var green = Convert.ToInt32(hex.Substring(2, 2), 16);
        var blue = Convert.ToInt32(hex.Substring(4, 2), 16);
        return $"rgba({red},{green},{blue},{alpha.ToString("0.###", CultureInfo.InvariantCulture)})";
    }

    private static bool DrawingObjectHidden(XElement drawingObject)
    {
        var hidden = drawingObject.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "cNvPr")
            ?.Attribute("hidden")?.Value;
        return string.Equals(hidden, "1", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(hidden, "true", StringComparison.OrdinalIgnoreCase);
    }

    private static string DrawingTransform(XElement drawingObject)
    {
        var transform = drawingObject.Descendants(A + "xfrm").FirstOrDefault();
        var parts = new List<string>(3);
        if (int.TryParse(
                (string)transform?.Attribute("rot"),
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var rotation) &&
            rotation != 0)
        {
            parts.Add($"rotate({rotation / 60000d:0.###}deg)");
        }

        var flipHorizontal = ParseBoolean((string)transform?.Attribute("flipH"));
        var flipVertical = ParseBoolean((string)transform?.Attribute("flipV"));
        if (flipHorizontal && flipVertical)
            parts.Add("scale(-1,-1)");
        else if (flipHorizontal)
            parts.Add("scaleX(-1)");
        else if (flipVertical)
            parts.Add("scaleY(-1)");

        return string.Join(' ', parts);
    }

    private static double EmuToPixels(string value)
        => double.TryParse(
               value,
               NumberStyles.Float,
               CultureInfo.InvariantCulture,
               out var emu)
            ? emu / 9525d
            : 0d;

    private static Dictionary<string, PackageRelationship> ReadPartRelationships(
        ZipArchive archive,
        string sourcePart)
    {
        var result = new Dictionary<string, PackageRelationship>(
            StringComparer.OrdinalIgnoreCase);
        var entry = archive.GetEntry(RelationshipsPathFor(sourcePart));
        if (entry is null)
            return result;

        XDocument document;
        using (var stream = entry.Open())
            document = XDocument.Load(stream);
        foreach (var relationship in document.Root?.Elements(Rel + "Relationship") ?? [])
        {
            var id = (string)relationship.Attribute("Id");
            var target = (string)relationship.Attribute("Target");
            var type = (string)relationship.Attribute("Type");
            if (string.IsNullOrEmpty(id) ||
                string.IsNullOrEmpty(target) ||
                string.IsNullOrEmpty(type))
                continue;

            result[id] = new PackageRelationship(
                type,
                ResolvePartPath(sourcePart, target));
        }

        return result;
    }

    private static string RelationshipsPathFor(string partPath)
    {
        var directory = (Path.GetDirectoryName(partPath) ?? string.Empty).Replace('\\', '/');
        var fileName = Path.GetFileName(partPath);
        return string.IsNullOrEmpty(directory)
            ? $"_rels/{fileName}.rels"
            : $"{directory}/_rels/{fileName}.rels";
    }

    private static string ResolvePartPath(string sourcePart, string target)
    {
        try
        {
            var source = new Uri(
                "http://package/" + sourcePart.Replace('\\', '/').TrimStart('/'));
            return new Uri(source, target.Replace('\\', '/'))
                .AbsolutePath.TrimStart('/');
        }
        catch
        {
            return target.TrimStart('/');
        }
    }

    private static string DrawingCaption(XElement drawingObject)
        => drawingObject.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "cNvPr")
            ?.Attribute("name")?.Value ?? string.Empty;

    private sealed record PackageRelationship(string Type, string PartPath);

    private static void ReadColumnLayout(XmlReader reader, ColumnLayout[] columns)
    {
        var first = Math.Max(1, ParseInteger(reader.GetAttribute("min"), 1));
        var last = Math.Min(MaxColumns, ParseInteger(reader.GetAttribute("max"), first));
        if (last < first)
            return;

        var width = double.TryParse(
            reader.GetAttribute("width"),
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var characters)
            ? Math.Clamp((int)Math.Round(characters * 7d + 5d), 28, 480)
            : 96;
        var hidden = ParseBoolean(reader.GetAttribute("hidden"));
        var styleIndex = ParseInteger(reader.GetAttribute("style"), -1);
        for (var column = first - 1; column < last; column++)
            columns[column] = new ColumnLayout(width, hidden, styleIndex);
    }

    private static IReadOnlyDictionary<int, CellFormat> ReadStyles(ZipArchive archive)
    {
        var result = new Dictionary<int, CellFormat>();
        var entry = ResolveStylesEntry(archive);
        if (entry is null)
            return result;

        XDocument document;
        using (var stream = entry.Open())
            document = XDocument.Load(stream);

        var customFormats = document.Descendants()
            .Where(element => element.Name.LocalName == "numFmt")
            .Select(element => new
            {
                Id = ParseInteger((string)element.Attribute("numFmtId"), -1),
                Code = (string)element.Attribute("formatCode"),
            })
            .Where(item => item.Id >= 0 && !string.IsNullOrWhiteSpace(item.Code))
            .GroupBy(item => item.Id)
            .ToDictionary(group => group.Key, group => group.First().Code);

        var themeColors = ReadThemeColors(archive);
        var fonts = StyleElements(document, "fonts", "font")
            .Select(element => ReadFontCss(element, themeColors))
            .ToArray();
        var fills = StyleElements(document, "fills", "fill")
            .Select(element => ReadFillCss(element, themeColors))
            .ToArray();
        var borders = StyleElements(document, "borders", "border")
            .Select(element => ReadBorderCss(element, themeColors))
            .ToArray();
        var cellFormats = document.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == "cellXfs");
        if (cellFormats is null)
            return result;

        var index = 0;
        foreach (var element in cellFormats.Elements()
                     .Where(child => child.Name.LocalName == "xf"))
        {
            var numberFormatId = ParseInteger(
                (string)element.Attribute("numFmtId"),
                0);
            customFormats.TryGetValue(numberFormatId, out var formatCode);
            var alignment = element.Elements()
                .FirstOrDefault(child => child.Name.LocalName == "alignment");
            var css = new List<string>(4);
            var fontId = ParseInteger((string)element.Attribute("fontId"), -1);
            if (fontId >= 0 && fontId < fonts.Length && !string.IsNullOrWhiteSpace(fonts[fontId]))
                css.Add(fonts[fontId]);
            var fillId = ParseInteger((string)element.Attribute("fillId"), -1);
            if (fillId > 1 && fillId < fills.Length && !string.IsNullOrWhiteSpace(fills[fillId]))
                css.Add(fills[fillId]);
            var borderId = ParseInteger((string)element.Attribute("borderId"), -1);
            if (borderId >= 0 &&
                borderId < borders.Length &&
                !string.IsNullOrWhiteSpace(borders[borderId]))
                css.Add(borders[borderId]);

            var vertical = (string)alignment?.Attribute("vertical");
            if (!string.IsNullOrWhiteSpace(vertical))
            {
                var cssVertical = vertical switch
                {
                    "top" => "top",
                    "center" => "middle",
                    "bottom" => "bottom",
                    _ => null,
                };
                if (cssVertical is not null)
                    css.Add($"vertical-align:{cssVertical}");
            }
            var indent = Math.Clamp(
                ParseInteger((string)alignment?.Attribute("indent"), 0),
                0,
                8);
            if (indent > 0)
                css.Add($"padding-left:{10 + indent * 9}px");

            result[index++] = new CellFormat(
                numberFormatId,
                formatCode,
                ParseBoolean((string)alignment?.Attribute("wrapText")),
                (string)alignment?.Attribute("horizontal"),
                css.Count == 0 ? null : string.Join(';', css));
        }

        return result;
    }

    private static IEnumerable<XElement> StyleElements(
        XDocument document,
        string containerName,
        string elementName)
    {
        var container = document.Descendants()
            .FirstOrDefault(element => element.Name.LocalName == containerName);
        return container?.Elements()
            .Where(element => element.Name.LocalName == elementName) ?? [];
    }

    private static string ReadFontCss(
        XElement font,
        IReadOnlyList<string> themeColors)
    {
        var css = new List<string>(6);
        if (font.Elements().Any(element => element.Name.LocalName == "b"))
            css.Add("font-weight:700");
        if (font.Elements().Any(element => element.Name.LocalName == "i"))
            css.Add("font-style:italic");

        var decorations = new List<string>(2);
        var underline = font.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "u");
        if (underline is not null &&
            !string.Equals(
                (string)underline.Attribute("val"),
                "none",
                StringComparison.OrdinalIgnoreCase))
            decorations.Add("underline");
        if (font.Elements().Any(element => element.Name.LocalName == "strike"))
            decorations.Add("line-through");
        if (decorations.Count > 0)
            css.Add($"text-decoration:{string.Join(' ', decorations)}");

        var size = font.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "sz");
        if (double.TryParse(
                (string)size?.Attribute("val"),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var points))
        {
            var pixels = Math.Clamp(points * 96d / 72d, 8d, 96d);
            css.Add($"font-size:{pixels.ToString("0.#", CultureInfo.InvariantCulture)}px");
        }

        var color = ParseColor(
            font.Elements().FirstOrDefault(element => element.Name.LocalName == "color"),
            themeColors);
        if (color is not null)
            css.Add($"color:{color}");

        var name = (string)font.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "name")
            ?.Attribute("val");
        if (!string.IsNullOrWhiteSpace(name))
        {
            var safeName = Regex.Replace(name, @"[^\p{L}\p{N} _-]", string.Empty);
            if (!string.IsNullOrWhiteSpace(safeName))
                css.Add($"font-family:'{safeName.Trim()}'");
        }

        return css.Count == 0 ? null : string.Join(';', css);
    }

    private static string ReadFillCss(
        XElement fill,
        IReadOnlyList<string> themeColors)
    {
        var pattern = fill.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "patternFill");
        if (pattern is not null &&
            string.Equals(
                (string)pattern.Attribute("patternType"),
                "solid",
                StringComparison.OrdinalIgnoreCase))
        {
            var color = ParseColor(
                pattern.Elements().FirstOrDefault(element => element.Name.LocalName == "fgColor"),
                themeColors);
            if (color is not null)
                return $"background:{color}";
        }

        var gradient = fill.Elements()
            .FirstOrDefault(element => element.Name.LocalName == "gradientFill");
        if (gradient is null)
            return null;

        var colors = gradient.Descendants()
            .Where(element => element.Name.LocalName == "stop")
            .Select(element => ParseColor(
                element.Elements().FirstOrDefault(child =>
                    child.Name.LocalName is "srgbClr" or "schemeClr" or "sysClr"),
                themeColors))
            .Where(color => color is not null)
            .Take(4)
            .ToArray();
        if (colors.Length < 2)
            return null;

        var degree = ParseInteger((string)gradient.Attribute("degree"), 0);
        return $"background:linear-gradient({degree}deg,{string.Join(',', colors)})";
    }

    private static string ReadBorderCss(
        XElement border,
        IReadOnlyList<string> themeColors)
    {
        var css = new List<string>(4);
        foreach (var name in new[]
                 {
                     "left",
                     "right",
                     "top",
                     "bottom",
                 })
        {
            var element = border.Elements()
                .FirstOrDefault(child => child.Name.LocalName == name);
            var lineStyle = (string)element?.Attribute("style");
            if (string.IsNullOrWhiteSpace(lineStyle) ||
                string.Equals(lineStyle, "none", StringComparison.OrdinalIgnoreCase))
                continue;

            var (width, style) = lineStyle switch
            {
                "medium" => ("2px", "solid"),
                "thick" => ("3px", "solid"),
                "double" => ("3px", "double"),
                "dotted" or "hair" => ("1px", "dotted"),
                "dashed" or "mediumDashed" or "dashDot" or "mediumDashDot" or
                    "dashDotDot" or "mediumDashDotDot" or "slantDashDot" => ("1px", "dashed"),
                _ => ("1px", "solid"),
            };
            var color = ParseColor(
                element.Elements().FirstOrDefault(child => child.Name.LocalName == "color"),
                themeColors) ?? "#808080";
            css.Add($"border-{name}:{width} {style} {color}");
        }

        return css.Count == 0 ? null : string.Join(';', css);
    }

    private static string ParseColor(
        XElement element,
        IReadOnlyList<string> themeColors)
    {
        if (element is null)
            return null;

        var rgb = (string)element.Attribute("rgb");
        if (!string.IsNullOrWhiteSpace(rgb))
        {
            var hex = rgb.Trim();
            if (hex.Length == 8)
                hex = hex[2..];
            if (hex.Length == 6 && Regex.IsMatch(hex, "^[0-9A-Fa-f]{6}$"))
                return ApplyTint(
                    "#" + hex.ToUpperInvariant(),
                    ParseDouble(element.Attribute("tint"), 0));
        }

        var theme = ParseInteger((string)element.Attribute("theme"), -1);
        if (theme >= 0 && theme < themeColors.Count)
        {
            return ApplyTint(
                themeColors[theme],
                ParseDouble(element.Attribute("tint"), 0));
        }

        var indexed = ParseInteger((string)element.Attribute("indexed"), -1);
        return indexed switch
        {
            0 or 8 or 64 => "#000000",
            1 or 9 or 65 => "#FFFFFF",
            2 or 10 => "#FF0000",
            3 or 11 => "#00FF00",
            4 or 12 => "#0000FF",
            5 or 13 => "#FFFF00",
            6 or 14 => "#FF00FF",
            7 or 15 => "#00FFFF",
            _ => null,
        };
    }

    private static IReadOnlyList<string> ReadThemeColors(ZipArchive archive)
    {
        try
        {
            var target = ReadRelationships(archive).Values
                .FirstOrDefault(value =>
                    value.EndsWith("theme1.xml", StringComparison.OrdinalIgnoreCase));
            var entry = !string.IsNullOrWhiteSpace(target)
                ? archive.GetEntry(ResolvePartPath(target))
                : archive.GetEntry("xl/theme/theme1.xml");
            if (entry is null)
                return [];

            XDocument document;
            using (var stream = entry.Open())
                document = XDocument.Load(stream);

            var scheme = document.Descendants()
                .FirstOrDefault(element => element.Name.LocalName == "clrScheme");
            if (scheme is null)
                return [];

            // SpreadsheetML theme indices use light/dark pairs before accent colours.
            string[] slots = ["lt1", "dk1", "lt2", "dk2", "accent1", "accent2", "accent3",
                "accent4", "accent5", "accent6", "hlink", "folHlink"];
            var colors = new List<string>(slots.Length);
            foreach (var name in slots)
            {
                var slot = scheme.Element(scheme.Name.Namespace + name);
                var color = slot?.Elements().FirstOrDefault(element =>
                    element.Name.LocalName is "srgbClr" or "sysClr");
                var value = color?.Name.LocalName == "sysClr"
                    ? (string)color.Attribute("lastClr")
                    : (string)color?.Attribute("val");
                colors.Add(
                    value is { Length: 6 } &&
                    Regex.IsMatch(value, "^[0-9A-Fa-f]{6}$")
                        ? "#" + value.ToUpperInvariant()
                        : null);
            }

            return colors;
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[SpreadsheetPanel] theme colours: {e.Message}");
            return [];
        }
    }

    private static double ParseDouble(XAttribute attribute, double fallback)
        => double.TryParse(
            (string)attribute,
            NumberStyles.Float,
            CultureInfo.InvariantCulture,
            out var parsed)
            ? parsed
            : fallback;

    private static string ApplyTint(string color, double tint)
    {
        if (tint == 0 ||
            color is not { Length: 7 } ||
            !int.TryParse(color.AsSpan(1), NumberStyles.HexNumber, null, out var rgb))
            return color;

        var red = (rgb >> 16) & 0xFF;
        var green = (rgb >> 8) & 0xFF;
        var blue = rgb & 0xFF;
        int Tint(int channel)
        {
            var target = tint > 0 ? 255d : 0d;
            var value = channel + (target - channel) * Math.Abs(tint);
            return (int)Math.Clamp(Math.Round(value), 0, 255);
        }

        return $"#{Tint(red):X2}{Tint(green):X2}{Tint(blue):X2}";
    }

    private static ZipArchiveEntry ResolveStylesEntry(ZipArchive archive)
    {
        try
        {
            var target = ReadRelationships(archive).Values
                .FirstOrDefault(value =>
                    value.EndsWith("styles.xml", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrWhiteSpace(target))
            {
                var entry = archive.GetEntry(ResolvePartPath(target));
                if (entry is not null)
                    return entry;
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine($"[SpreadsheetPanel] styles relationship: {e.Message}");
        }

        return archive.GetEntry("xl/styles.xml");
    }

    private static int ParseInteger(string value, int fallback)
        => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static bool ParseBoolean(string value)
        => value is not null &&
           (value == "1" || bool.TryParse(value, out var parsed) && parsed);

    private static string ResolveSheetPath(ZipArchive archive, string sheetName)
    {
        var workbook = archive.GetEntry("xl/workbook.xml");
        if (workbook is null)
            return null;

        XDocument document;
        using (var stream = workbook.Open())
            document = XDocument.Load(stream);

        XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        var relationships = ReadRelationships(archive);

        foreach (var sheet in document.Root?.Element(main + "sheets")?.Elements(main + "sheet") ?? [])
        {
            var name = (string)sheet.Attribute("name");
            if (!string.IsNullOrEmpty(sheetName) &&
                !string.Equals(name, sheetName, StringComparison.OrdinalIgnoreCase))
                continue;

            var id = (string)sheet.Attribute(rel + "id");
            if (id is not null && relationships.TryGetValue(id, out var target))
                return ResolvePartPath(target);

            if (!string.IsNullOrEmpty(sheetName))
                continue;
        }

        return null;
    }

    private static string ResolvePartPath(string target)
    {
        if (string.IsNullOrWhiteSpace(target))
            return null;

        try
        {
            var baseUri = new Uri("http://package/xl/workbook.xml");
            return new Uri(baseUri, target.Replace('\\', '/'))
                .AbsolutePath.TrimStart('/');
        }
        catch
        {
            return "xl/" + target.TrimStart('/');
        }
    }

    private static bool TryGetColumnIndex(string key, out int column)
    {
        column = -1;
        if (string.IsNullOrWhiteSpace(key))
            return false;

        if (int.TryParse(key, out var numeric) && numeric >= 0)
        {
            column = numeric;
            return true;
        }

        if (TryParseCellReference(key, out _, out column))
            return true;

        if (key.All(char.IsLetter))
        {
            column = 0;
            foreach (var character in key)
                column = checked(column * 26 + char.ToUpperInvariant(character) - 'A' + 1);
            column--;
            return column >= 0;
        }

        return false;
    }

    private static bool TryParseCellReference(
        string reference,
        out int row,
        out int column)
    {
        row = 0;
        column = 0;
        if (string.IsNullOrWhiteSpace(reference))
            return false;

        var letters = 0;
        while (letters < reference.Length && char.IsLetter(reference[letters]))
        {
            column = checked(column * 26 + char.ToUpperInvariant(reference[letters]) - 'A' + 1);
            letters++;
        }

        if (letters == 0 ||
            letters == reference.Length ||
            !int.TryParse(reference.AsSpan(letters), out row) ||
            row < 1)
            return false;

        column--;
        return column >= 0;
    }

    private static bool TryParseRange(string reference, out MergedRange range)
    {
        range = null;
        if (string.IsNullOrWhiteSpace(reference))
            return false;

        var parts = reference.Split(':');
        if (parts.Length is < 1 or > 2 ||
            !TryParseCellReference(parts[0], out var startRow, out var startColumn))
            return false;

        if (parts.Length == 1)
        {
            range = new MergedRange(startRow, startColumn, startRow, startColumn);
            return true;
        }

        if (!TryParseCellReference(parts[1], out var endRow, out var endColumn))
            return false;

        range = new MergedRange(
            Math.Min(startRow, endRow),
            Math.Min(startColumn, endColumn),
            Math.Max(startRow, endRow),
            Math.Max(startColumn, endColumn));
        return true;
    }

    /// <summary>
    /// v5.7.0: the worksheets in the order the workbook lists them, each with the row count from its
    /// <c>dimension</c> element - which sits at the very start of the worksheet part, so nothing else has to
    /// be parsed (a test workbook is 25 MB).
    /// </summary>
    private static List<SheetInfo> ReadSheets(string path)
    {
        var sheets = new List<SheetInfo>();
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var workbook = archive.GetEntry("xl/workbook.xml");
            if (workbook is null)
                return sheets;

            XDocument document;
            using (var stream = workbook.Open())
                document = XDocument.Load(stream);

            XNamespace main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            XNamespace rel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            var relationships = ReadRelationships(archive);

            foreach (var sheet in document.Root?.Element(main + "sheets")?.Elements(main + "sheet") ?? [])
            {
                var name = (string)sheet.Attribute("name");
                var id = (string)sheet.Attribute(rel + "id");
                if (string.IsNullOrEmpty(name) || id is null || !relationships.TryGetValue(id, out var target))
                    continue;

                sheets.Add(new SheetInfo(name, RowCount(archive, ResolvePartPath(target))));
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine(e.Message);
        }

        return sheets;
    }

    private static Dictionary<string, string> ReadRelationships(ZipArchive archive)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var entry = archive.GetEntry("xl/_rels/workbook.xml.rels");
        if (entry is null)
            return map;

        using var stream = entry.Open();
        var document = XDocument.Load(stream);
        XNamespace rel = "http://schemas.openxmlformats.org/package/2006/relationships";
        foreach (var relationship in document.Root?.Elements(rel + "Relationship") ?? [])
        {
            var id = (string)relationship.Attribute("Id");
            var target = (string)relationship.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                map[id] = target;
        }

        return map;
    }

    /// <summary>The end row of a worksheet's dimension, read from the head of the part only.</summary>
    private static int RowCount(ZipArchive archive, string sheetPath)
    {
        try
        {
            var entry = archive.GetEntry(sheetPath);
            if (entry is null)
                return 0;

            using var stream = entry.Open();
            var buffer = new byte[4096];
            var read = stream.Read(buffer, 0, buffer.Length);
            var head = Encoding.UTF8.GetString(buffer, 0, read);
            var match = Regex.Match(head, "dimension[^>]*ref=\"[A-Za-z]+\\d+:[A-Za-z]+(\\d+)\"");
            return match.Success && int.TryParse(match.Groups[1].Value, out var rows) ? rows : 0;
        }
        catch (Exception e)
        {
            Debug.WriteLine(e.Message);
            return 0;
        }
    }

    private static string ColumnName(int index)
    {
        var name = string.Empty;
        for (var i = index; i >= 0; i = i / 26 - 1)
            name = (char)('A' + i % 26) + name;
        return name;
    }
}
