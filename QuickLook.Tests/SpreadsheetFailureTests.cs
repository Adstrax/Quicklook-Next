// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLook.Plugin.OfficeViewer;
using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace QuickLook.Tests;

internal class SpreadsheetFailureTests : SettingsFixture
{
    public override void Setup()
    {
        base.Setup();
        OfficePanelCache.ResetForTests();
    }

    public override void Teardown()
    {
        OfficePanelCache.ResetForTests();
        base.Teardown();
    }

    public void ADamagedWorkbookUsesTheSharedFailurePage()
    {
        var path = Path.Combine(Root, "damaged.xlsx");
        File.WriteAllText(path, "not an OOXML workbook");

        var content = SpreadsheetPanel.BuildContent(path, null, 0, []);

        Assert.NotNull(content.RenderError, "the workbook is marked as a failed render");
        Assert.True(content.Html.Contains("This workbook cannot be read: damaged.xlsx.", StringComparison.Ordinal),
            "the workbook failure identifies the exact file");
        Assert.True(content.Html.Contains("background:#FFFFFF", StringComparison.Ordinal),
            "the failure page has an opaque white background");
        Assert.True(content.Html.Contains("align-items:center", StringComparison.Ordinal) &&
                    content.Html.Contains("justify-content:center", StringComparison.Ordinal),
            "the workbook failure is centered");
    }

    public void AValidMinimalWorkbookStillRendersItsRows()
    {
        var path = Path.Combine(Root, "valid.xlsx");
        WriteMinimalWorkbook(path);

        var content = SpreadsheetPanel.BuildContent(path, null, 0, []);

        Assert.Null(content.RenderError, "the shared failure handling does not reject valid workbooks");
        Assert.True(content.Html.Contains(">Readable workbook<", StringComparison.Ordinal),
            "the worksheet cell content is still rendered");
        Assert.True(content.Html.Contains(">A</th>", StringComparison.Ordinal),
            "the normal table header is still generated");
    }

    public void MergeAcrossAWindowBoundaryReservesItsVisibleColumns()
    {
        var path = Path.Combine(Root, "continued.xlsx");
        WriteMinimalWorkbook(path, """
            <worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <dimension ref="A1:D5"/>
              <cols><col min="2" max="2" hidden="1"/></cols>
              <sheetData>
                <row r="1"><c r="A1"><v>100</v></c></row>
                <row r="2"><c r="D2"><f>2+3</f><v>5</v></c></row>
                <row r="3" hidden="1"><c r="D3"><v>6</v></c></row>
                <row r="4"><c r="D4"><f>3+4</f><v>7</v></c></row>
                <row r="5"><c r="D5"><v>8</v></c></row>
              </sheetData>
              <mergeCells count="1"><mergeCell ref="A1:C4"/></mergeCells>
            </worksheet>
            """);

        var content = SpreadsheetPanel.BuildContent(path, null, 1, []);
        Assert.Null(content.RenderError, "continued merge renders successfully");
        Assert.True(content.Html.Contains("colspan=\"2\" rowspan=\"2\"", StringComparison.Ordinal),
            "only the visible rows and columns of the continued merge occupy space");
        Assert.True(content.Html.Contains("Formula: =2+3", StringComparison.Ordinal) &&
                    content.Html.Contains("Formula: =3+4", StringComparison.Ordinal),
            "formulas after a continued merge survive a hidden row");
    }

    public void MergedCellsAndFormulasAreVisible()
    {
        var path = Path.Combine(Root, "formatted.xlsx");
        WriteMinimalWorkbook(path);

        var content = SpreadsheetPanel.BuildContent(path, null, 0, []);

        Assert.Null(content.RenderError, "formatting metadata does not fail the workbook");
        Assert.True(content.Html.Contains("colspan=\"3\"", StringComparison.Ordinal),
            "a merged spreadsheet cell spans its visible columns");
        Assert.True(content.Html.Contains("Formula: =1+1", StringComparison.Ordinal),
            "a formula is preserved alongside its calculated value");
        Assert.True(content.Html.Contains("class=\"formula\"", StringComparison.Ordinal),
            "the formula has a distinct visible presentation");
        Assert.True(content.Html.Contains(">2026-12-01<", StringComparison.Ordinal),
            "a styled Excel date is parsed and displayed as a date");
        Assert.True(content.Html.Contains("12.50%", StringComparison.Ordinal),
            "a percentage style is preserved");
        Assert.True(content.Html.Contains("&#165;1,234.50", StringComparison.Ordinal),
            "a custom currency style is preserved");
        Assert.True(content.Html.Contains("style=\"width:173px\"", StringComparison.Ordinal),
            "custom column width is preserved");
        Assert.True(content.Html.Contains("height:40px", StringComparison.Ordinal),
            "a custom row height is preserved");
        Assert.True(content.Html.Contains("class=\"wrap-text\"", StringComparison.Ordinal),
            "explicit Excel text wrapping is preserved");
        Assert.True(content.Html.Contains("class=\"cell-right\"", StringComparison.Ordinal),
            "numeric cells align to the right like Excel");
        Assert.True(content.Html.Contains("font-weight:700", StringComparison.Ordinal),
            "bold cell fonts are preserved");
        Assert.True(content.Html.Contains("color:#C00000", StringComparison.Ordinal),
            "font colours are preserved");
        Assert.True(content.Html.Contains("background:#FFF2CC", StringComparison.Ordinal),
            "spreadsheet theme index zero resolves to Light 1 even when Dark 1 is listed first");
        Assert.True(content.Html.Contains("border-left:1px solid #FF0000", StringComparison.Ordinal),
            "cell borders are preserved");
        Assert.True(content.Html.Contains("vertical-align:middle", StringComparison.Ordinal),
            "vertical alignment is preserved");
        Assert.True(content.Html.Contains("class=\"cell-center\"", StringComparison.Ordinal),
            "column-level horizontal alignment is preserved");
        Assert.True(content.Html.Contains("class=\"no-grid\"", StringComparison.Ordinal),
            "hidden worksheet gridlines are respected");
        Assert.True(content.Html.Contains("position:sticky", StringComparison.Ordinal) &&
                    content.Html.Contains("left:52px", StringComparison.Ordinal) &&
                    content.Html.Contains("top:31px", StringComparison.Ordinal),
            "frozen panes become sticky rows and columns");
        Assert.False(content.Html.Contains("Hidden row value", StringComparison.Ordinal),
            "hidden worksheet rows are omitted");
        Assert.False(content.Html.Contains(">F</th>", StringComparison.Ordinal),
            "hidden worksheet columns are omitted");
    }

    public void DatesBooleansAndMarkupAreDisplayedSafely()
    {
        Assert.Equal(
            "2026-12-01",
            SpreadsheetPanel.FormatCellValue(new DateTime(2026, 12, 1)),
            "date-only values do not include a time");
        Assert.Equal(
            "2026-12-01 13:45:09",
            SpreadsheetPanel.FormatCellValue(new DateTime(2026, 12, 1, 13, 45, 9)),
            "date-time values remain readable");
        Assert.Equal(
            "TRUE",
            SpreadsheetPanel.FormatCellValue(true),
            "Excel booleans use spreadsheet notation");
        Assert.Equal(
            "&lt;tag&gt; &amp; value",
            SpreadsheetPanel.FormatCellValue("<tag> & value"),
            "cell text is HTML encoded");
        Assert.Equal(
            "12.50%",
            SpreadsheetPanel.FormatCellValue(0.125, 10),
            "built-in percentage formatting is understood");
        Assert.Equal(
            "&#165;1,234.50",
            SpreadsheetPanel.FormatCellValue(1234.5, 164, "\"¥\"#,##0.00"),
            "custom currency formatting is understood");
    }

    public void WorksheetDrawingsChartsAndPicturesAreRendered()
    {
        var path = Path.Combine(Root, "drawings.xlsx");
        WriteMinimalWorkbook(path);
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = SpreadsheetPanel.BuildContent(
                path,
                "Sheet1",
                0,
                [new SpreadsheetPanel.SheetInfo("Sheet1", 6)],
                imageFolder,
                "office-preview.local");

            Assert.Null(content.RenderError, "drawing parts do not fail the workbook");
            Assert.True(
                content.Html.Contains(
                    "data-sheet-object=\"image\"",
                    StringComparison.Ordinal) &&
                content.Html.Contains(
                    "src=\"https://office-preview.local/sheet-image-0.png\"",
                    StringComparison.Ordinal),
                "embedded worksheet pictures are extracted and displayed");
            Assert.True(
                Directory.GetFiles(imageFolder, "sheet-image-0.*").Length == 1,
                "the worksheet picture is written to the preview image folder");
            Assert.True(
                content.Html.Contains(
                    "data-sheet-object=\"chart\"",
                    StringComparison.Ordinal) &&
                content.Html.Contains(
                    "data-chart-kind=\"pie\"",
                    StringComparison.Ordinal) &&
                content.Html.Contains(
                    "data-chart=\"slice\"",
                    StringComparison.Ordinal),
                "worksheet charts are rendered from their cached chart data");
            Assert.True(
                content.Html.Contains("Embedded note", StringComparison.Ordinal),
                "worksheet text boxes remain visible");
            Assert.True(
                content.Html.Contains(
                    "data-sheet-object=\"image\" data-anchor-row=\"2\"",
                    StringComparison.Ordinal) &&
                content.Html.Contains("style=\"left:", StringComparison.Ordinal),
                "drawing objects retain their one-based worksheet anchor row and exact placement");
            Assert.True(
                content.Html.Contains(
                    "data-sheet-object=\"chart\" data-anchor-row=\"7\"",
                    StringComparison.Ordinal),
                "the chart stays anchored to the row recorded in the drawing part");
            Assert.True(
                content.Html.Contains(
                    "data-sheet-object=\"text\" data-anchor-row=\"8\"",
                    StringComparison.Ordinal) &&
                content.Html.Contains("data-z-order=\"2\"", StringComparison.Ordinal) &&
                content.Html.Contains(
                    "transform:rotate(90deg) scaleX(-1)",
                    StringComparison.Ordinal),
                "shape rotation, horizontal flip and drawing order are retained");
            Assert.True(
                content.Html.Contains(">21</td>", StringComparison.Ordinal),
                "blank worksheet rows are extended far enough to contain an anchored drawing");
            var header = System.Text.RegularExpressions.Regex.Match(
                content.Html,
                "<div class=\"head\">(.*?)</div>").Groups[1].Value;
            Assert.True(
                header.Contains("rows 1–21", StringComparison.Ordinal) &&
                header.Contains(" populated rows", StringComparison.Ordinal),
                "the worksheet header separates the displayed range from the populated row count; actual: " +
                header);
            Assert.True(
                content.Html.Contains(
                    "left:-16.667%;top:-28.571%;width:166.667%;height:142.857%",
                    StringComparison.Ordinal),
                "srcRect crop values are converted into a non-stretching image frame");
            Assert.True(
                content.Html.Contains("background:#FFF2CC", StringComparison.Ordinal) &&
                content.Html.Contains("border:2px dashed #C00000", StringComparison.Ordinal) &&
                content.Html.Contains(
                    "box-shadow:1.9px 1.9px 5.3px rgba(0,0,0,0.35)",
                    StringComparison.Ordinal),
                "worksheet shape fill, dashed outline and shadow are preserved");
            var textMarkup = System.Text.RegularExpressions.Regex.Match(
                content.Html,
                "<div class=\"sheet-object-text\">(.*?)</div>").Groups[1].Value;
            Assert.True(
                textMarkup.Contains("text-align:center", StringComparison.Ordinal) &&
                textMarkup.Contains("font-weight:700", StringComparison.Ordinal) &&
                textMarkup.Contains("font-style:italic", StringComparison.Ordinal) &&
                textMarkup.Contains("text-decoration:underline", StringComparison.Ordinal) &&
                textMarkup.Contains("font-size:24px", StringComparison.Ordinal) &&
                textMarkup.Contains("color:#1F4E79", StringComparison.Ordinal) &&
                textMarkup.Contains("font-family:&#39;Consolas&#39;", StringComparison.Ordinal) &&
                textMarkup.Contains("<br>", StringComparison.Ordinal),
                "worksheet text boxes retain paragraph alignment, run styles and line breaks; actual: " +
                textMarkup);
            Assert.Equal(
                imageFolder,
                content.ImageFolder,
                "the rendered page keeps ownership of its extracted pictures");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void AWorkbookWithoutItsMainPartUsesTheSharedFailurePage()
    {
        var path = Path.Combine(Root, "missing-workbook.xlsx");
        WriteZip(path, "docProps/core.xml", "<coreProperties/>");

        var content = SpreadsheetPanel.BuildContent(path, null, 0, []);

        Assert.NotNull(content.RenderError, "a workbook without xl/workbook.xml cannot be rendered");
        Assert.True(content.Html.Contains(
                "This workbook cannot be read: missing-workbook.xlsx.",
                StringComparison.Ordinal),
            "the missing workbook part reaches a failure page named after the file");
    }

    public void ATruncatedWorkbookUsesTheSharedFailurePage()
    {
        var path = Path.Combine(Root, "truncated.xlsx");
        WriteTruncatedZip(path, "xl/workbook.xml", "<workbook/>");

        var content = SpreadsheetPanel.BuildContent(path, null, 0, []);

        Assert.NotNull(content.RenderError, "a truncated workbook is a failed render");
        Assert.True(content.Html.Contains(
                "This workbook cannot be read: truncated.xlsx.",
                StringComparison.Ordinal),
            "the truncated workbook reaches a failure page named after the file");
    }

    public void AFailedWorkbookIsNotKeptInThePreviewCache()
    {
        var path = Path.Combine(Root, "damaged-cache.xlsx");
        File.WriteAllText(path, "not an OOXML workbook");
        var calls = 0;

        OfficePanelContent Build(string folder)
        {
            calls++;
            return SpreadsheetPanel.BuildContent(path, null, 0, []).WithImageFolder(folder);
        }

        var first = OfficePanelCache.Get(path, Build);
        var second = OfficePanelCache.Get(path, Build);

        try
        {
            Assert.Equal(2, calls, "a failed workbook is parsed again on the next preview");
            Assert.NotNull(first.RenderError, "the first preview keeps its failure");
            Assert.NotNull(second.RenderError, "the retry keeps its failure");
        }
        finally
        {
            OfficeImageStore.Cleanup(first.ImageFolder);
            OfficeImageStore.Cleanup(second.ImageFolder);
        }
    }

    private static void WriteZip(string path, string name, string content)
    {
        using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);
        Add(archive, name, content);
    }

    private static void WriteTruncatedZip(string path, string name, string content)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
            Add(archive, name, content);

        var bytes = buffer.ToArray();
        var truncated = new byte[Math.Max(1, bytes.Length / 2)];
        Array.Copy(bytes, truncated, truncated.Length);
        File.WriteAllBytes(path, truncated);
    }

    private static void Add(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
    }

    private static void Add(ZipArchive archive, string name, byte[] content)
    {
        var entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        stream.Write(content);
    }

    private static void WriteMinimalWorkbook(string path, string sheetXml = null)
    {
        using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);
        Add(
            archive,
            "[Content_Types].xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Default Extension="png" ContentType="image/png"/>
              <Override PartName="/xl/workbook.xml"
                  ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/styles.xml"
                  ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml"
                  ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
              <Override PartName="/xl/drawings/drawing1.xml"
                  ContentType="application/vnd.openxmlformats-officedocument.drawing+xml"/>
              <Override PartName="/xl/charts/chart1.xml"
                  ContentType="application/vnd.openxmlformats-officedocument.drawingml.chart+xml"/>
            </Types>
            """);
        Add(
            archive,
            "_rels/.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1"
                  Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument"
                  Target="xl/workbook.xml"/>
            </Relationships>
            """);
        Add(
            archive,
            "xl/workbook.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook
                xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets><sheet name="Sheet1" sheetId="1" r:id="rId1"/></sheets>
            </workbook>
            """);
        Add(
            archive,
            "xl/_rels/workbook.xml.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1"
                  Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet"
                  Target="worksheets/sheet1.xml"/>
              <Relationship Id="rId2"
                  Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles"
                  Target="styles.xml"/>
            </Relationships>
            """);
        Add(
            archive,
            "xl/styles.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
              <numFmts count="1">
                <numFmt numFmtId="164" formatCode="&quot;¥&quot;#,##0.00"/>
              </numFmts>
              <fonts count="3">
                <font><sz val="11"/><name val="Calibri"/></font>
                <font><b/><sz val="14"/><color rgb="FFC00000"/><name val="Arial"/></font>
                <font><i/><u/><sz val="12"/><color rgb="FF1F4E79"/><name val="Consolas"/></font>
              </fonts>
              <fills count="3">
                <fill><patternFill patternType="none"/></fill>
                <fill><patternFill patternType="gray125"/></fill>
                <fill><patternFill patternType="solid"><fgColor theme="0"/></patternFill></fill>
              </fills>
              <borders count="2">
                <border/>
                <border>
                  <left style="thin"><color rgb="FFFF0000"/></left>
                  <right style="thin"><color rgb="FFFF0000"/></right>
                  <top style="thin"><color rgb="FFFF0000"/></top>
                  <bottom style="thin"><color rgb="FFFF0000"/></bottom>
                </border>
              </borders>
              <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
              <cellXfs count="6">
                <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
                <xf numFmtId="14" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormats="1"/>
                <xf numFmtId="10" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormats="1"/>
                <xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormats="1"/>
                <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1">
                  <alignment wrapText="1" vertical="top"/>
                </xf>
                <xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0"
                    applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1">
                  <alignment horizontal="center" vertical="center"/>
                </xf>
              </cellXfs>
              <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
            </styleSheet>
            """);
        Add(
            archive,
            "xl/theme/theme1.xml",
            """
            <a:theme xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <a:themeElements><a:clrScheme name="Test">
                <a:dk1><a:sysClr val="windowText" lastClr="000000"/></a:dk1>
                <a:lt1><a:sysClr val="window" lastClr="FFF2CC"/></a:lt1>
              </a:clrScheme></a:themeElements>
            </a:theme>
            """);
        Add(
            archive,
            "xl/worksheets/sheet1.xml",
            sheetXml ?? """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <worksheet
                xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"
                xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <dimension ref="A1:F6"/>
              <sheetViews>
                <sheetView showGridLines="0" workbookViewId="0">
                  <pane xSplit="1" ySplit="1" topLeftCell="B2" activePane="bottomRight" state="frozen"/>
                </sheetView>
              </sheetViews>
              <cols>
                <col min="1" max="1" width="24" customWidth="1" style="5"/>
                <col min="2" max="2" width="12" customWidth="1"/>
                <col min="3" max="3" width="16" customWidth="1"/>
                <col min="4" max="4" width="14" customWidth="1"/>
                <col min="5" max="5" width="18" customWidth="1"/>
                <col min="6" max="6" width="5" hidden="1"/>
              </cols>
              <sheetData>
                <row r="1" ht="30" customHeight="1">
                  <c r="A1" t="inlineStr"><is><t>Name</t></is></c>
                  <c r="B1" t="inlineStr"><is><t>Value</t></is></c>
                  <c r="C1" t="inlineStr"><is><t>Status</t></is></c>
                  <c r="D1" t="inlineStr"><is><t>Percent</t></is></c>
                  <c r="E1" t="inlineStr"><is><t>Currency</t></is></c>
                  <c r="F1" t="inlineStr"><is><t>Hidden</t></is></c>
                </row>
                <row r="2">
                  <c r="A2" t="inlineStr"><is><t>Readable workbook</t></is></c>
                  <c r="B2"><f>1+1</f><v>2</v></c>
                  <c r="C2" t="b"><v>1</v></c>
                  <c r="D2" s="2"><v>0.125</v></c>
                  <c r="E2" s="3"><v>1234.5</v></c>
                  <c r="F2" t="inlineStr"><is><t>Hidden value</t></is></c>
                </row>
                <row r="3">
                  <c r="A3" t="inlineStr"><is><t>Date</t></is></c>
                  <c r="B3"><v>10</v></c>
                  <c r="C3" s="1"><v>46357</v></c>
                </row>
                <row r="4">
                  <c r="A4" t="inlineStr"><is><t>Merged heading</t></is></c>
                  <c r="B4" t="inlineStr"><is><t></t></is></c>
                  <c r="C4" t="inlineStr"><is><t></t></is></c>
                </row>
                <row r="5">
                  <c r="A5" s="4" t="inlineStr"><is><t>A long wrapped cell stays inside its column</t></is></c>
                </row>
                <row r="6" hidden="1">
                  <c r="A6" t="inlineStr"><is><t>Hidden row value</t></is></c>
                </row>
              </sheetData>
              <mergeCells count="1"><mergeCell ref="A4:C4"/></mergeCells>
              <drawing r:id="rId1"/>
            </worksheet>
            """);
        Add(
            archive,
            "xl/worksheets/_rels/sheet1.xml.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1"
                  Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/drawing"
                  Target="../drawings/drawing1.xml"/>
            </Relationships>
            """);
        Add(
            archive,
            "xl/drawings/drawing1.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <xdr:wsDr
                xmlns:xdr="http://schemas.openxmlformats.org/drawingml/2006/spreadsheetDrawing"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <xdr:twoCellAnchor>
                <xdr:from><xdr:col>5</xdr:col><xdr:colOff>0</xdr:colOff>
                  <xdr:row>1</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
                <xdr:to><xdr:col>8</xdr:col><xdr:colOff>0</xdr:colOff>
                  <xdr:row>5</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
                <xdr:pic>
                  <xdr:nvPicPr><xdr:cNvPr id="2" name="Embedded picture"/><xdr:cNvPicPr/>
                  </xdr:nvPicPr>
                  <xdr:blipFill>
                    <a:blip r:embed="rId1"/>
                    <a:srcRect l="10000" t="20000" r="30000" b="10000"/>
                    <a:stretch><a:fillRect/></a:stretch>
                  </xdr:blipFill>
                  <xdr:spPr/>
                </xdr:pic>
                <xdr:clientData/>
              </xdr:twoCellAnchor>
              <xdr:twoCellAnchor>
                <xdr:from><xdr:col>5</xdr:col><xdr:colOff>0</xdr:colOff>
                  <xdr:row>6</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
                <xdr:to><xdr:col>11</xdr:col><xdr:colOff>0</xdr:colOff>
                  <xdr:row>20</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
                <xdr:graphicFrame>
                  <xdr:nvGraphicFramePr><xdr:cNvPr id="3" name="Traffic chart"/>
                  <xdr:cNvGraphicFramePr/></xdr:nvGraphicFramePr>
                  <a:graphic><a:graphicData
                      uri="http://schemas.openxmlformats.org/drawingml/2006/chart">
                    <c:chart r:id="rId2"/>
                  </a:graphicData></a:graphic>
                </xdr:graphicFrame>
                <xdr:clientData/>
              </xdr:twoCellAnchor>
              <xdr:twoCellAnchor>
                <xdr:from><xdr:col>1</xdr:col><xdr:colOff>0</xdr:colOff>
                  <xdr:row>7</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:from>
                <xdr:to><xdr:col>4</xdr:col><xdr:colOff>0</xdr:colOff>
                  <xdr:row>10</xdr:row><xdr:rowOff>0</xdr:rowOff></xdr:to>
                <xdr:sp>
                  <xdr:nvSpPr><xdr:cNvPr id="4" name="Note"/><xdr:cNvSpPr/></xdr:nvSpPr>
                  <xdr:spPr>
                    <a:xfrm rot="5400000" flipH="1"/>
                    <a:solidFill><a:srgbClr val="FFF2CC"/></a:solidFill>
                    <a:ln w="19050">
                      <a:solidFill><a:srgbClr val="C00000"/></a:solidFill>
                      <a:prstDash val="dash"/>
                    </a:ln>
                    <a:effectLst>
                      <a:outerShdw blurRad="50800" dist="25400" dir="2700000">
                        <a:srgbClr val="000000"><a:alpha val="35000"/></a:srgbClr>
                      </a:outerShdw>
                    </a:effectLst>
                  </xdr:spPr>
                  <xdr:txBody><a:bodyPr/><a:lstStyle/>
                    <a:p>
                      <a:pPr algn="ctr"/>
                      <a:r>
                        <a:rPr b="1" i="1" u="sng" sz="1800">
                          <a:solidFill><a:srgbClr val="1F4E79"/></a:solidFill>
                          <a:latin typeface="Consolas"/>
                        </a:rPr>
                        <a:t>Embedded note</a:t>
                      </a:r>
                      <a:br/>
                      <a:r><a:rPr u="none"/><a:t>Second line</a:t></a:r>
                    </a:p>
                  </xdr:txBody>
                </xdr:sp>
                <xdr:clientData/>
              </xdr:twoCellAnchor>
            </xdr:wsDr>
            """);
        Add(
            archive,
            "xl/drawings/_rels/drawing1.xml.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1"
                  Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"
                  Target="../media/image1.png"/>
              <Relationship Id="rId2"
                  Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart"
                  Target="../charts/chart1.xml"/>
            </Relationships>
            """);
        Add(
            archive,
            "xl/charts/chart1.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart>
                <c:title><c:tx><c:rich><a:bodyPr/>
                  <a:p><a:r><a:t>Traffic sources</a:t></a:r></a:p>
                </c:rich></c:tx></c:title>
                <c:plotArea><c:pieChart>
                  <c:ser>
                    <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Visits</c:v></c:pt>
                    </c:strCache></c:strRef></c:tx>
                    <c:cat><c:strLit>
                      <c:pt idx="0"><c:v>Direct</c:v></c:pt>
                      <c:pt idx="1"><c:v>Search</c:v></c:pt>
                    </c:strLit></c:cat>
                    <c:val><c:numLit>
                      <c:pt idx="0"><c:v>70</c:v></c:pt>
                      <c:pt idx="1"><c:v>30</c:v></c:pt>
                    </c:numLit></c:val>
                  </c:ser>
                </c:pieChart></c:plotArea>
              </c:chart>
            </c:chartSpace>
            """);
        Add(
            archive,
            "xl/media/image1.png",
            Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII="));
    }
}
