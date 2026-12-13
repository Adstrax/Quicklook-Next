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
using System.Threading;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace QuickLook.Plugin.OfficeViewer;

/// <summary>
/// v3.11.0: turns a .docx into the page the Word preview shows - headings, formatted runs, lists, tables and
/// pictures - so the file can be read in the app's own window instead of through the Windows system preview
/// component.
/// <para>
/// v5.7.0: the preview is one column in a single scroll - the page area is white throughout and the column
/// holds the section's own paper measure, capped there so it never reads wider than Word prints. The pages are
/// deliberately not drawn as pages:
/// Word records its page boundaries as "the last layout broke here", and this renderer does not lay text out
/// the way Word does, so the breaks do not survive (the abstract came out across two sheets and the table of
/// contents on one). Two pieces Word users notice first are drawn as part of that:
/// </para>
/// <list type="bullet">
/// <item><description>the table of contents. Its entries live inside <c>w:hyperlink</c> elements, and the
/// renderer used to look only at a paragraph's direct <c>w:r</c> children - so every entry came out as an
/// empty paragraph (the "目录 is blank" report). Runs are now collected through the inline wrappers
/// (<c>w:hyperlink</c>, <c>w:ins</c>, <c>w:smartTag</c>, <c>w:sdt</c>), while <c>w:instrText</c> stays out so
/// the field instruction itself cannot leak into the page;</description></item>
/// <item><description>the bookmark targets the TOC links to (<c>w:bookmarkStart w:name="_Toc..."</c>), which
/// are emitted as element ids so both the TOC and the rail can jump to a heading.</description></item>
/// </list>
/// </summary>
internal static class DocxToHtml
{
    private const int MaxParagraphs = 4000;
    private const int MaxImages = 64;

    private static readonly XNamespace W = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static readonly XNamespace R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";
    private static readonly XNamespace Wp =
        "http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing";

    internal static OfficePanelContent Convert(string path, string imageFolder, string imageHost,
        CancellationToken cancellation = default)
    {
        cancellation.ThrowIfCancellationRequested();
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var document = ReadXml(archive, "word/document.xml");
            var styles = ReadXml(archive, "word/styles.xml");
            var numbering = ReadXml(archive, "word/numbering.xml");
            var rels = ReadRels(archive, "word/_rels/document.xml.rels");
            if (document is null)
            {
                return Failure(
                    path,
                    "Not a valid Word document.",
                    new InvalidDataException("word/document.xml is missing."),
                    imageFolder);
            }

            var paragraphStyles = BuildStyleMap(styles);
            var defaultParagraphStyle = paragraphStyles.Values.FirstOrDefault(style =>
                (string)style.Attribute(W + "default") is "1" or "true" or "on");
            var defaultParagraphProperties = styles?.Root?.Element(W + "docDefaults")
                ?.Element(W + "pPrDefault")?.Element(W + "pPr");
            var numberingFormats = BuildNumberingFormats(numbering);

            var body = document.Root?.Element(W + "body");
            var geometry = ReadPageGeometry(document);
            var html = new StringBuilder();
            var outline = new List<OfficeNavEntry>();
            var listBuffer = new List<string>();
            var paragraphCount = 0;
            var imageCount = 0;
            var headingIndex = 0;

            // Emits the pending list items, so a run of them becomes one <ol>/<ul> instead of one list each.
            void FlushListBuffer()
            {
                if (listBuffer.Count == 0)
                    return;

                FlushList(html, listBuffer, numberingFormats);
                listBuffer.Clear();
            }

            // v5.7.0: a cheap first pass over the body's own paragraphs. Word's table of contents stores
            // bookmark anchors, and they go stale the moment the document is edited without updating the
            // field - the reported file points at _Toc228813823 while its body carries _Toc224322068 - so a
            // row has to be matched to the paragraph it *names* instead of trusted. The pass also gives every
            // paragraph an index, which is what the rendered ids and the rail's targets use.
            var blocks = body is null ? [] : DocumentBlocks(body).ToList();
            var paragraphs = blocks.Where(node => node.Name == W + "p").ToList();
            var headingLevels = new int[paragraphs.Count];
            var byText = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var tocRows = new List<(int Index, OfficeTocRow Row)>();
            for (var i = 0; i < paragraphs.Count; i++)
            {
                cancellation.ThrowIfCancellationRequested();
                var properties = paragraphs[i].Element(W + "pPr");
                var styleId = (string)properties?.Element(W + "pStyle")?.Attribute(W + "val");
                var styleName = styleId is not null && paragraphStyles.TryGetValue(styleId, out var style)
                    ? (string)style.Element(W + "name")?.Attribute(W + "val")
                    : null;
                var level = TocLevel(styleId, styleName);
                if (level > 0)
                {
                    var row = ReadTocRow(paragraphs[i], level);
                    if (row is not null)
                        tocRows.Add((i, row));
                    continue;
                }

                var text = Normalize(Flatten(paragraphs[i]));
                headingLevels[i] = GetHeadingLevel(properties, styleId, styleName, paragraphStyles);
                if (text.Length > 0 && !byText.ContainsKey(text))
                    byText[text] = i;
            }

            var tocTargets = new Dictionary<int, int>();
            foreach (var (index, row) in tocRows)
            {
                if (byText.TryGetValue(row.Text, out var target))
                    tocTargets[index] = target;
            }

            var navTargets = new HashSet<int>(tocTargets.Values);
            var tocByIndex = tocRows.ToDictionary(t => t.Index, t => t.Row);

            var blankRun = false;

            void RenderBlock(XElement node, int index)
            {
                if (node.Name == W + "p")
                {
                    if (++paragraphCount > MaxParagraphs)
                        return;

                    // v5.7.0: a section of this document begins on a new page by way of a run of empty
                    // paragraphs (there is no w:br w:type="page" anywhere in it - five of them stand between
                    // the abstract and the English one, and twelve runs of four or more are spread through the
                    // body). While the pages were drawn that run was simply the foot of a page; in one column
                    // it is a screenful of nothing, so a run is collapsed to a single blank line. One empty
                    // paragraph is a deliberate gap and stays as it is.
                    var blank = Flatten(node).Trim().Length == 0 && !node.Descendants(W + "drawing").Any();
                    if (blank && blankRun)
                        return;

                    blankRun = blank;

                    var tocTarget = tocTargets.TryGetValue(index, out var target) ? target : (int?)null;
                    var item = ParagraphToHtml(node, headingLevels[index], paragraphStyles,
                        defaultParagraphStyle, defaultParagraphProperties, numberingFormats, rels, archive,
                        imageFolder, imageHost, ref imageCount, outline, ref headingIndex,
                        index, tocByIndex.TryGetValue(index, out var row) ? row : null,
                        tocTarget, tocTarget is { } targetIndex && headingLevels[targetIndex] > 0,
                        navTargets);
                    if (item is null)
                        return;

                    if (item.IsListItem)
                    {
                        listBuffer.Add(item.Html);
                        return;
                    }

                    FlushListBuffer();
                    html.Append(item.Html);
                }
                else if (node.Name == W + "tbl")
                {
                    blankRun = false;
                    FlushListBuffer();
                    html.Append(TableToHtml(node, paragraphStyles, defaultParagraphStyle,
                        defaultParagraphProperties, rels, archive, imageFolder, imageHost, ref imageCount));
                }
            }

            if (body is not null)
            {
                // v5.7.0: the document is one column and the pages are not cut. Word records its boundaries as
                // "the last layout broke here", and that layout is not the one this renderer produces - the
                // abstract came out across two sheets while the table of contents sat on one - so the breaks a
                // reader was shown were not the document's own. A single column also has neither the bands of
                // backdrop a sheet leaves when the window is not the paper's shape, nor a blank foot on a page
                // whose content happens to be short.
                var index = 0;
                foreach (var node in blocks)
                {
                    cancellation.ThrowIfCancellationRequested();
                    RenderBlock(node, node.Name == W + "p" ? index++ : -1);
                }

                FlushListBuffer();
            }

            var sb = new StringBuilder();
            sb.Append("<!DOCTYPE html><html><head><meta charset=\"utf-8\"><style>");
            AppendCss(sb, geometry);
            sb.Append("</style></head><body><main class=\"doc-reading-area\" id=\"ql-word-reading-area\"><div class=\"doc\">")
              .Append(html)
              .Append("</div></main>")
              .Append("""
                  <div id="ql-word-scrollbar" role="scrollbar" aria-label="Scroll document"
                       aria-controls="ql-word-reading-area" aria-orientation="vertical" tabindex="0" hidden>
                    <div id="ql-word-scroll-thumb"></div>
                  </div>
                  """)
              .Append(DocumentScript(geometry, outline))
              .Append("<span id=\"ql-word-layout-ready\" hidden></span></body></html>");

            return new OfficePanelContent
            {
                Html = sb.ToString(),
                Navigation = outline,
                ImageFolder = imageFolder,
            };
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            return Failure(
                path,
                "This Word document cannot be read.",
                e,
                imageFolder);
        }
    }

    private static OfficePanelContent Failure(
        string path,
        string title,
        Exception error,
        string imageFolder) =>
        new()
        {
            Html = OfficeErrorPage.BuildForFile(
                path,
                title,
                OfficeFailureDetails.Describe(error)),
            ImageFolder = imageFolder,
            RenderError = error,
        };

    private static XDocument ReadXml(ZipArchive archive, string entryName)
    {
        var entry = archive.GetEntry(entryName);
        if (entry is null)
            return null;

        using var stream = entry.Open();
        return XDocument.Load(stream, LoadOptions.None);
    }

    private static Dictionary<string, string> ReadRels(ZipArchive archive, string entryName)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var entry = archive.GetEntry(entryName);
        if (entry is null)
            return map;

        using var stream = entry.Open();
        var rels = XDocument.Load(stream);
        const string relNs = "http://schemas.openxmlformats.org/package/2006/relationships";
        foreach (var rel in rels.Root?.Elements(XName.Get("Relationship", relNs)) ?? [])
        {
            var id = (string)rel.Attribute("Id");
            var target = (string)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
                map[id] = target;
        }

        return map;
    }

    private static IEnumerable<XElement> DocumentBlocks(XElement container)
    {
        foreach (var node in container.Elements())
        {
            if (node.Name == W + "p" || node.Name == W + "tbl")
                yield return node;
            else if (node.Name == W + "sdt" && node.Element(W + "sdtContent") is { } content)
            {
                foreach (var block in DocumentBlocks(content))
                    yield return block;
            }
        }
    }

    private static Dictionary<string, XElement> BuildStyleMap(XDocument styles)
    {
        var map = new Dictionary<string, XElement>(StringComparer.OrdinalIgnoreCase);
        if (styles?.Root is null)
            return map;

        foreach (var style in styles.Root.Elements(W + "style"))
        {
            var id = (string)style.Attribute(W + "styleId");
            if (!string.IsNullOrEmpty(id) && (string)style.Attribute(W + "type") is null or "paragraph")
                map[id] = style;
        }

        return map;
    }

    private static Dictionary<string, string> BuildNumberingFormats(XDocument numbering)
    {
        var formats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (numbering?.Root is null)
            return formats;

        var abstractFormats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var abs in numbering.Root.Elements(W + "abstractNum"))
        {
            var id = (string)abs.Attribute(W + "abstractNumId");
            var level = abs.Elements(W + "lvl").FirstOrDefault();
            var fmt = (string)level?.Element(W + "numFmt")?.Attribute(W + "val");
            if (id is not null && fmt is not null)
                abstractFormats[id] = fmt;
        }

        foreach (var num in numbering.Root.Elements(W + "num"))
        {
            var id = (string)num.Attribute(W + "numId");
            var absId = (string)num.Element(W + "abstractNumId")?.Attribute(W + "val");
            if (id is not null && absId is not null && abstractFormats.TryGetValue(absId, out var fmt))
                formats[id] = fmt;
        }

        return formats;
    }

    private sealed record ParagraphResult(string Html, bool IsListItem);

    /// <summary>v5.7.0: one entry of a Word table of contents, read before the page is rendered.</summary>
    private sealed record OfficeTocRow(int Level, string Text, string Page, string Anchor, bool Bold);

    /// <summary>
    /// v5.7.0: the text and the page number of a TOC entry, which Word separates with a tab, plus the
    /// bookmark its hyperlink points at (which may be stale) and its emphasis.
    /// </summary>
    private static OfficeTocRow ReadTocRow(XElement paragraph, int level)
    {
        var text = new StringBuilder();
        var page = new StringBuilder();
        var bold = false;
        var inPageNumber = false;

        foreach (var run in RunsOf(paragraph))
        {
            if (run.Element(W + "rPr")?.Element(W + "b") is not null)
                bold = true;

            foreach (var node in run.Nodes())
            {
                if (node is not XElement el)
                    continue;

                if (el.Name == W + "t")
                    (inPageNumber ? page : text).Append(el.Value);
                else if (el.Name == W + "tab")
                    inPageNumber = true;
                else if (el.Name == W + "br")
                    text.Append(' ');
            }
        }

        var entry = Normalize(text.ToString());
        var pageText = page.ToString().Trim();
        if (entry.Length == 0 && pageText.Length == 0)
            return null;

        var anchor = paragraph.Descendants(W + "hyperlink")
            .Select(h => (string)h.Attribute(W + "anchor"))
            .FirstOrDefault(a => !string.IsNullOrEmpty(a));

        return new OfficeTocRow(level, entry, pageText, anchor, bold);
    }

    /// <summary>Whitespace collapsed, so a TOC entry matches the heading it names.</summary>
    private static string Normalize(string value) =>
        string.Join(' ', value.Split([' ', '\t', '\u00a0', '\u3000'], StringSplitOptions.RemoveEmptyEntries));

    private static ParagraphResult ParagraphToHtml(
        XElement paragraph,
        int headingLevel,
        Dictionary<string, XElement> paragraphStyles,
        XElement defaultParagraphStyle,
        XElement defaultParagraphProperties,
        Dictionary<string, string> numberingFormats,
        Dictionary<string, string> rels,
        ZipArchive archive,
        string imageFolder,
        string imageHost,
        ref int imageCount,
        List<OfficeNavEntry> outline,
        ref int headingIndex,
        int index,
        OfficeTocRow tocRow,
        int? tocTarget,
        bool targetIsHeading,
        HashSet<int> navTargets)
    {
        var pPr = paragraph.Element(W + "pPr");
        var anchor = AnchorOf(paragraph);

        var numId = pPr?.Element(W + "numPr")?.Element(W + "numId")?.Attribute(W + "val")?.Value;
        var isListItem = numId is not null;

        if (tocRow is not null)
            return new ParagraphResult(TocRowToHtml(tocRow, tocTarget, targetIsHeading, outline), false);

        var sb = new StringBuilder();
        AppendInline(sb, paragraph, rels, archive, imageFolder, imageHost, ref imageCount);

        // Empty paragraphs still produce a blank line.
        if (sb.Length == 0)
            sb.Append("<br>");

        var styleAttr = ParagraphStyle(pPr, paragraphStyles, defaultParagraphStyle,
            defaultParagraphProperties, isListItem && headingLevel == 0);
        // v5.7.0: a paragraph a TOC row resolves to gets an id of its own; a bookmark keeps its name.
        var navId = index >= 0 && navTargets.Contains(index) ? $"nav-{index}" : null;
        var idAttr = navId is not null || anchor is not null
            ? $" id=\"{WebUtility.HtmlEncode(navId ?? anchor)}\""
            : string.Empty;

        if (isListItem && headingLevel == 0)
        {
            var fmt = numId is not null && numberingFormats.TryGetValue(numId, out var f) ? f : null;
            var ordered = fmt is "decimal" or "lowerLetter" or "upperLetter" or "lowerRoman" or "upperRoman";
            return new ParagraphResult($"<li{idAttr}{styleAttr} data-ordered=\"{ordered}\">{sb}</li>", true);
        }

        if (headingLevel > 0)
        {
            var h = Math.Min(headingLevel, 6);
            var id = navId ?? anchor ?? $"h{++headingIndex}";
            var text = Flatten(paragraph).Trim();
            if (text.Length > 0)
                outline.Add(new OfficeNavEntry(text, id, headingLevel - 1));

            // A heading can be the outline's target even when Word has no bookmark on it. The generated id must
            // be emitted too, otherwise selecting that row - or reporting the current row while scrolling -
            // points at an element that does not exist.
            return new ParagraphResult(
                $"<h{h} id=\"{WebUtility.HtmlEncode(id)}\"{styleAttr}>{sb}</h{h}>",
                false);
        }

        return new ParagraphResult($"<p{idAttr}{styleAttr}>{sb}</p>", false);
    }

    /// <summary>
    /// v5.7.0: one row of the table of contents - the entry, a dotted leader and the page number, linked to
    /// the paragraph the entry names. When the field is stale the link uses the paragraph's own id; when the
    /// entry cannot be matched at all the row still reads as text rather than pointing nowhere.
    /// </summary>
    private static string TocRowToHtml(
        OfficeTocRow row, int? targetIndex, bool targetIsHeading, List<OfficeNavEntry> outline)
    {
        var target = targetIndex is { } index
            ? $"nav-{index}"
            : row.Anchor;

        // The rail is the document's outline, which for a table of contents is the table itself: a thesis
        // carries no heading styles at all, so its TOC rows are the only record of what its sections are
        // called and where each one starts.
        if (!targetIsHeading && !string.IsNullOrEmpty(row.Text))
            outline.Add(new OfficeNavEntry(
                row.Text, target ?? $"toc-{outline.Count}", row.Level - 1));

        var style = row.Bold ? " class=\"toc-text toc-bold\"" : " class=\"toc-text\"";
        var body =
            $"<span{style}>{WebUtility.HtmlEncode(row.Text)}</span>" +
            "<span class=\"toc-dots\"></span>" +
            $"<span class=\"toc-page\">{WebUtility.HtmlEncode(row.Page)}</span>";

        var content = string.IsNullOrEmpty(target)
            ? body
            : $"<a href=\"#{WebUtility.HtmlEncode(target)}\">{body}</a>";

        return $"<div class=\"toc-row toc-l{row.Level}\">{content}</div>";
    }

    /// <summary>
    /// v5.7.0: the runs of a paragraph, in document order, seen through the inline wrappers Word puts them
    /// in (<c>w:hyperlink</c> for a TOC entry or a link, <c>w:ins</c>, <c>w:smartTag</c>, <c>w:sdt</c>).
    /// </summary>
    private static IEnumerable<XElement> RunsOf(XElement container)
    {
        foreach (var node in container.Elements())
        {
            if (node.Name == W + "r")
                yield return node;
            else if (node.Name != W + "del" &&
                     (node.Name == W + "hyperlink" || node.Name == W + "ins" ||
                      node.Name == W + "smartTag" || node.Name == W + "sdt" ||
                      node.Name == W + "sdtContent"))
            {
                foreach (var run in RunsOf(node))
                    yield return run;
            }
        }
    }

    /// <summary>The plain text of a paragraph, wrappers included - used for outline labels.</summary>
    private static string Flatten(XElement paragraph) =>
        string.Concat(RunsOf(paragraph).SelectMany(r => r.Elements(W + "t")).Select(t => t.Value));

    /// <summary>
    /// v5.7.0: emits a paragraph's content, keeping hyperlinks as links. Only the wrappers that can hold
    /// visible content are entered; <c>w:del</c> (deleted text) and <c>w:instrText</c> (field instructions)
    /// are left out.
    /// </summary>
    private static void AppendInline(
        StringBuilder sb,
        XElement container,
        Dictionary<string, string> rels,
        ZipArchive archive,
        string imageFolder,
        string imageHost,
        ref int imageCount)
    {
        foreach (var node in container.Elements())
        {
            if (node.Name == W + "r")
            {
                AppendRun(sb, node, rels, archive, imageFolder, imageHost, ref imageCount);
            }
            else if (node.Name == W + "hyperlink")
            {
                var target = (string)node.Attribute(W + "anchor");
                if (!string.IsNullOrEmpty(target))
                    sb.Append("<a href=\"#").Append(WebUtility.HtmlEncode(target)).Append("\">");

                AppendInline(sb, node, rels, archive, imageFolder, imageHost, ref imageCount);

                if (!string.IsNullOrEmpty(target))
                    sb.Append("</a>");
            }
            else if (node.Name == W + "ins" || node.Name == W + "smartTag" ||
                     node.Name == W + "sdt" || node.Name == W + "sdtContent")
            {
                AppendInline(sb, node, rels, archive, imageFolder, imageHost, ref imageCount);
            }
        }
    }

    private static string AnchorOf(XElement paragraph) =>
        paragraph.Descendants(W + "bookmarkStart")
            .Select(b => (string)b.Attribute(W + "name"))
            .FirstOrDefault(name => !string.IsNullOrEmpty(name) && name != "_GoBack");

    private static int TocLevel(string styleId, string styleName)
    {
        var probe = !string.IsNullOrEmpty(styleId) ? styleId : styleName;
        if (string.IsNullOrEmpty(probe) || !probe.StartsWith("toc", StringComparison.OrdinalIgnoreCase))
            return 0;

        var digits = new string(probe.SkipWhile(c => !char.IsDigit(c)).TakeWhile(char.IsDigit).ToArray());
        return int.TryParse(digits, out var level) && level is >= 1 and <= 9 ? level : 0;
    }

    private static int GetHeadingLevel(
        XElement properties, string styleId, string styleName, Dictionary<string, XElement> styles)
    {
        var level = ReadOutlineLevel(properties);
        var currentStyle = styleId;
        // Limit the walk to the number of styles in case a document has a circular basedOn chain.
        for (var i = 0; level is null && i < styles.Count && currentStyle is not null &&
             styles.TryGetValue(currentStyle, out var style); i++)
        {
            level = ReadOutlineLevel(style.Element(W + "pPr"));
            currentStyle = (string)style.Element(W + "basedOn")?.Attribute(W + "val");
        }

        return level ?? HeadingLevelFromName(styleId, styleName);
    }

    private static int? ReadOutlineLevel(XElement properties)
    {
        var value = (string)properties?.Element(W + "outlineLvl")?.Attribute(W + "val");
        // Word uses zero-based heading levels, with 9 reserved for body text.
        return int.TryParse(value, out var level) && level is >= 0 and <= 9
            ? level == 9 ? 0 : level + 1
            : null;
    }

    private static int HeadingLevelFromName(string styleId, string styleName)
    {
        var probe = string.Empty;
        if (!string.IsNullOrEmpty(styleName))
            probe = styleName.ToLowerInvariant();
        else if (!string.IsNullOrEmpty(styleId))
            probe = styleId.ToLowerInvariant();

        if (probe.Contains("heading") || probe.Contains("标题") || probe.Contains("titre") ||
            probe.Contains("rubrik") || probe.Contains("überschrift"))
        {
            for (var i = 1; i <= 9; i++)
            {
                if (probe.EndsWith(i.ToString()) || probe.EndsWith($" {i}") ||
                    (probe.Contains("标题") && probe.Contains(i.ToString())))
                {
                    return i;
                }
            }

            return 1;
        }

        return 0;
    }

    private static string ParagraphStyle(
        XElement properties, Dictionary<string, XElement> styles, XElement defaultStyle,
        XElement defaults, bool isListItem)
    {
        var layers = new List<XElement>();
        if (properties is not null)
            layers.Add(properties);
        var styleId = (string)properties?.Element(W + "pStyle")?.Attribute(W + "val");
        var style = styleId is not null && styles.TryGetValue(styleId, out var namedStyle)
            ? namedStyle : defaultStyle;
        var visited = new HashSet<XElement>();
        while (style is not null && visited.Add(style))
        {
            if (style.Element(W + "pPr") is { } styleProperties)
                layers.Add(styleProperties);
            var baseId = (string)style.Element(W + "basedOn")?.Attribute(W + "val");
            style = baseId is not null && styles.TryGetValue(baseId, out var parent) ? parent : null;
        }
        if (defaults is not null)
            layers.Add(defaults);

        string Read(string element, string attribute, string alternate = null)
        {
            foreach (var layer in layers)
            {
                var node = layer.Element(W + element);
                var value = (string)node?.Attribute(W + attribute);
                if (value is null && alternate is not null)
                    value = (string)node?.Attribute(W + alternate);
                if (value is not null)
                    return value;
            }
            return null;
        }

        var css = new StringBuilder();
        var alignment = Read("jc", "val") switch
        {
            "left" => "left",
            "start" => "start",
            "center" => "center",
            "right" => "right",
            "end" => "end",
            "both" or "distribute" => "justify",
            _ => null,
        };
        if (alignment is not null)
            css.Append("text-align:").Append(alignment).Append(';');

        void AddLength(string property, double value, string unit) =>
            css.Append(property).Append(':').Append(Number(value)).Append(unit).Append(';');

        void AddTwips(string property, string value)
        {
            if (int.TryParse(value, out var twips))
                AddLength(property, twips / 20d, "pt");
        }

        AddTwips("margin-top", Read("spacing", "before"));
        AddTwips("margin-bottom", Read("spacing", "after"));
        if (int.TryParse(Read("spacing", "line"), out var line) && line > 0)
        {
            var rule = Read("spacing", "lineRule");
            if (rule is "exact")
                AddLength("line-height", line / 20d, "pt");
            else if (rule is "atLeast")
                css.Append("line-height:max(1.2em,").Append(Number(line / 20d)).Append("pt);");
            else
                AddLength("line-height", line / 240d, string.Empty);
        }

        if (!isListItem)
        {
            AddTwips("margin-inline-start", Read("ind", "start", "left"));
            AddTwips("margin-inline-end", Read("ind", "end", "right"));
            foreach (var layer in layers)
            {
                var indent = layer.Element(W + "ind");
                if (int.TryParse((string)indent?.Attribute(W + "hangingChars"), out var hangingChars))
                    AddLength("text-indent", -hangingChars / 100d, "em");
                else if (int.TryParse((string)indent?.Attribute(W + "firstLineChars"), out var firstLineChars))
                    AddLength("text-indent", firstLineChars / 100d, "em");
                else if (int.TryParse((string)indent?.Attribute(W + "hanging"), out var hanging))
                    AddLength("text-indent", -hanging / 20d, "pt");
                else if (int.TryParse((string)indent?.Attribute(W + "firstLine"), out var firstLine))
                    AddLength("text-indent", firstLine / 20d, "pt");
                else
                    continue;
                break;
            }
        }

        return css.Length > 0 ? $" style=\"{css}\"" : string.Empty;
    }

    private static void AppendRun(
        StringBuilder sb,
        XElement run,
        Dictionary<string, string> rels,
        ZipArchive archive,
        string imageFolder,
        string imageHost,
        ref int imageCount)
    {
        var rPr = run.Element(W + "rPr");
        var extra = string.Empty;

        if (rPr is not null)
        {
            var css = new List<string>();
            if (rPr.Element(W + "b") is not null)
                css.Add("font-weight:bold");
            if (rPr.Element(W + "i") is not null)
                css.Add("font-style:italic");
            if (rPr.Element(W + "strike") is not null)
                css.Add("text-decoration:line-through");
            if (rPr.Element(W + "u") is not null)
                css.Add("text-decoration:underline");
            var color = rPr.Element(W + "color")?.Attribute(W + "val")?.Value;
            if (!string.IsNullOrEmpty(color) && color.Length >= 6)
                css.Add($"color:#{color[..6]}");
            var size = rPr.Element(W + "sz")?.Attribute(W + "val")?.Value;
            if (int.TryParse(size, out var halfPoints) && halfPoints > 0)
                css.Add($"font-size:{halfPoints / 2f}pt");
            var highlight = rPr.Element(W + "highlight")?.Attribute(W + "val")?.Value;
            if (!string.IsNullOrEmpty(highlight))
                css.Add($"background:{HighlightColor(highlight)}");
            var vertAlign = rPr.Element(W + "vertAlign")?.Attribute(W + "val")?.Value;
            if (vertAlign == "superscript")
                css.Add("vertical-align:super;font-size:smaller");
            else if (vertAlign == "subscript")
                css.Add("vertical-align:sub;font-size:smaller");

            if (css.Count > 0)
                extra = $" style=\"{string.Join(";", css)}\"";
        }

        var content = new StringBuilder();
        foreach (var node in run.Nodes())
        {
            if (node is XElement el)
            {
                if (el.Name == W + "t")
                {
                    content.Append(WebUtility.HtmlEncode(el.Value));
                }
                else if (el.Name == W + "br")
                {
                    content.Append("<br>");
                }
                else if (el.Name == W + "tab")
                {
                    content.Append("&emsp;");
                }
                else if (el.Name == W + "drawing" && imageCount < MaxImages)
                {
                    var img = ExtractImage(el, rels, archive, imageFolder, imageHost, imageCount);
                    if (img is not null)
                    {
                        content.Append(img);
                        imageCount++;
                    }
                }
            }
            else if (node is XText text)
            {
                content.Append(WebUtility.HtmlEncode(text.Value));
            }
        }

        if (content.Length == 0)
            return;

        sb.Append("<span").Append(extra).Append('>').Append(content).Append("</span>");
    }

    /// <summary>
    /// v5.7.0: writes the picture next to the page instead of inlining it, scaled to the size the page
    /// draws it at (see <see cref="OfficeImageStore"/>).
    /// </summary>
    private static string ExtractImage(
        XElement drawing,
        Dictionary<string, string> rels,
        ZipArchive archive,
        string imageFolder,
        string imageHost,
        int imageCount)
    {
        if (string.IsNullOrEmpty(imageFolder))
            return null;

        var chartId = drawing.Descendants(C + "chart")
            .FirstOrDefault()?.Attribute(R + "id")?.Value;
        if (!string.IsNullOrEmpty(chartId) && rels.TryGetValue(chartId, out var chartTarget))
        {
            var chartPath = ResolvePackagePath("word/document.xml", chartTarget);
            var chartEntry = archive.GetEntry(chartPath);
            if (chartEntry is not null)
            {
                using var chartStream = chartEntry.Open();
                var chartSvg = OfficeChartRenderer.Render(
                    XDocument.Load(chartStream, LoadOptions.None));
                if (chartSvg.Length > 0)
                {
                    var width = DrawingWidthPixels(drawing);
                    var style = width > 0
                        ? $" style=\"max-width:{width.ToString(CultureInfo.InvariantCulture)}px\""
                        : string.Empty;
                    return $"<span class=\"word-chart\"{style}>{chartSvg}</span>";
                }
            }
        }

        var embed = drawing.Descendants(A + "blip").FirstOrDefault()?.Attribute(R + "embed")?.Value;
        if (embed is null || !rels.TryGetValue(embed, out var target))
            return null;

        // Relationship targets are OPC part names, not Windows paths. ZIP
        // entries are always separated with '/', so resolving them relative to
        // word/document.xml must keep OPC's separator and dot-segment rules.
        var mediaPath = ResolvePackagePath("word/document.xml", target);
        var entry = archive.GetEntry(mediaPath);
        if (entry is null)
            return null;

        var bytes = OfficeImageStore.ReadEntryBytes(entry);
        if (bytes is not { Length: > 0 })
            return null;

        // The drawing's extent is in EMU; the page draws it at 96 dpi.
        var displayWidth = DrawingWidthPixels(drawing);

        var name = OfficeImageStore.Save(imageFolder, bytes, displayWidth, $"img{imageCount}");
        if (name is null)
            return null;

        return $"<img src=\"https://{imageHost}/{name}\" alt=\"\">";
    }

    private static double DrawingWidthPixels(XElement drawing)
    {
        var extent = drawing.Descendants(Wp + "extent").FirstOrDefault();
        return extent is not null &&
               long.TryParse(
                   (string)extent.Attribute("cx"),
                   NumberStyles.Integer,
                   CultureInfo.InvariantCulture,
                   out var cx) &&
               cx > 0
            ? cx / 9525d
            : 0d;
    }

    /// <summary>
    /// Resolves an OPC relationship target relative to the part that owns the
    /// relationship. The result is the exact key used by ZipArchive: forward
    /// slashes, no leading slash, and dot segments folded away.
    /// </summary>
    private static string ResolvePackagePath(string sourcePart, string target)
    {
        target = target.Replace('\\', '/').Trim();

        // A fragment belongs to the relationship reference, not the package part.
        var fragment = target.IndexOf('#');
        if (fragment >= 0)
            target = target[..fragment];

        try
        {
            target = Uri.UnescapeDataString(target);
        }
        catch
        {
            // A malformed escape is still worth trying as a literal part name.
        }

        var segments = new List<string>();
        if (!target.StartsWith('/'))
        {
            var ownerSlash = sourcePart.LastIndexOf('/');
            if (ownerSlash > 0)
            {
                segments.AddRange(
                    sourcePart[..ownerSlash].Split('/', StringSplitOptions.RemoveEmptyEntries));
            }
        }

        foreach (var segment in target.TrimStart('/').Split('/'))
        {
            if (segment.Length == 0 || segment == ".")
                continue;

            if (segment == "..")
            {
                if (segments.Count > 0)
                    segments.RemoveAt(segments.Count - 1);
                continue;
            }

            segments.Add(segment);
        }

        return string.Join('/', segments);
    }

    /// <summary>
    /// v5.7.1: the width Word gives a table, as CSS. <c>&lt;w:tblW w:w="5000" w:type="pct"/&gt;</c> is the
    /// common case and means "the full width of the text column" - the count is in fiftieths of a percent.
    /// The converter used to drop this and emit a bare <c>&lt;table&gt;</c>, so the browser laid every table
    /// out from its content instead of from Word's measure: the reported thesis has 21 tables that all ask
    /// for 100 %, and the first of them came out 719 px against a 660 px measure. A table wider than the
    /// sheet is what puts a horizontal scrollbar along the foot of the page, and it also strayed past the
    /// paper's own margin. <c>w:type="dxa"</c> is an absolute width in twips; <c>auto</c> and <c>nil</c>
    /// say nothing, and then the content decides, as before. The width is capped at 100 % because a table
    /// Word allowed to run into the margin (a 120 % table) would only bring the scrollbar back.
    /// </summary>
    private static string TableStyle(XElement tableProperties)
    {
        if (tableProperties is null)
            return null;

        var style = new StringBuilder();
        var width = tableProperties.Element(W + "tblW");
        var type = (string)width?.Attribute(W + "type");
        var declared = (string)width?.Attribute(W + "w");
        if (double.TryParse(declared, NumberStyles.Float, CultureInfo.InvariantCulture, out var amount) &&
            amount > 0)
        {
            if (string.Equals(type, "pct", StringComparison.OrdinalIgnoreCase))
                style.Append("width:").Append(Number(Math.Min(100, amount / 50d))).Append('%');
            else if (string.Equals(type, "dxa", StringComparison.OrdinalIgnoreCase))
                style.Append("width:").Append(Number(Pixels(amount))).Append("px");
        }

        // A fixed layout is Word's own instruction to keep the grid's columns rather than size them from
        // what is in them, and the two only agree once the width above is honoured.
        if (string.Equals((string)tableProperties.Element(W + "tblLayout")?.Attribute(W + "type"),
                "fixed", StringComparison.OrdinalIgnoreCase))
        {
            if (style.Length > 0)
                style.Append(';');
            style.Append("table-layout:fixed");
        }

        return style.Length == 0 ? null : style.ToString();
    }

    private static string TableToHtml(
        XElement table,
        Dictionary<string, XElement> paragraphStyles,
        XElement defaultParagraphStyle,
        XElement defaultParagraphProperties,
        Dictionary<string, string> rels,
        ZipArchive archive,
        string imageFolder,
        string imageHost,
        ref int imageCount)
    {
        var style = TableStyle(table.Element(W + "tblPr"));
        var sb = new StringBuilder("<table");
        if (style is not null)
            sb.Append(" style=\"").Append(style).Append('"');
        sb.Append("><tbody>");
        foreach (var row in table.Elements(W + "tr"))
        {
            sb.Append("<tr>");
            foreach (var cell in row.Elements(W + "tc"))
            {
                var cellHtml = new StringBuilder();
                foreach (var p in cell.Elements(W + "p"))
                {
                    var properties = p.Element(W + "pPr");
                    var styleId = (string)properties?.Element(W + "pStyle")?.Attribute(W + "val");
                    var level = ReadOutlineLevel(properties) ?? HeadingLevelFromName(styleId, null);
                    var para = ParagraphToHtml(p, level, paragraphStyles,
                        defaultParagraphStyle, defaultParagraphProperties,
                        new Dictionary<string, string>(), rels,
                        archive, imageFolder, imageHost, ref imageCount,
                        new List<OfficeNavEntry>(), ref UnusedHeadingIndex,
                        -1, null, null, false, EmptyNavTargets);
                    cellHtml.Append(para.IsListItem ? "<div>" + para.Html + "</div>" : para.Html);
                }

                var colspan = cell.Element(W + "tcPr")?.Element(W + "gridSpan")?.Attribute(W + "val")?.Value;
                sb.Append("<td");
                if (int.TryParse(colspan, out var span) && span > 1)
                    sb.Append(" colspan=\"").Append(span).Append('"');
                sb.Append('>').Append(cellHtml).Append("</td>");
            }
            sb.Append("</tr>");
        }
        sb.Append("</tbody></table>");
        return sb.ToString();
    }

    /// <summary>Headings inside table cells are not part of the outline, so their counter is thrown away.</summary>
    private static int UnusedHeadingIndex;

    private static readonly HashSet<int> EmptyNavTargets = [];

    private static void FlushList(
        StringBuilder html, List<string> items, Dictionary<string, string> numberingFormats)
    {
        var ordered = items.Any(i => i.Contains("data-ordered=\"True\"", StringComparison.OrdinalIgnoreCase));
        var tag = ordered ? "ol" : "ul";
        html.Append('<').Append(tag).Append('>');
        foreach (var item in items)
        {
            var clean = item.Replace(" data-ordered=\"True\"", string.Empty, StringComparison.OrdinalIgnoreCase)
                            .Replace(" data-ordered=\"False\"", string.Empty, StringComparison.OrdinalIgnoreCase);
            html.Append(clean);
        }
        html.Append("</").Append(tag).Append('>');
    }

    private static void AppendCss(StringBuilder sb, PageGeometry geometry)
    {
        // v3.17.0: fixed light paper rendering, independent of the app theme.
        var fg = "#1A1A1A";
        var border = "rgba(0,0,0,.12)";
        var headerBg = "rgba(0,0,0,.04)";
        var link = "#005FB8";
        sb.Append($"html,body{{height:100%}}body{{display:flow-root;margin:0;color:{fg};" +
            "font-family:'Segoe UI',Helvetica,Arial,sans-serif;font-size:14px;line-height:1.6}");
        sb.Append("html{scroll-behavior:smooth;scrollbar-width:none}");
        sb.Append("html::-webkit-scrollbar{display:none}");
        sb.Append("::-webkit-scrollbar{width:8px;height:8px}");
        sb.Append("""
            body:not(:has(> #ql-word-layout-ready)){visibility:hidden}
            #ql-word-scrollbar{position:fixed;z-index:10;top:3px;bottom:3px;right:0;width:12px;touch-action:none}
            #ql-word-scroll-thumb{position:absolute;top:0;right:2px;width:5px;border-radius:5px;background:rgba(0,0,0,.28)}
            #ql-word-scrollbar:is(:hover,:focus-visible,:active) #ql-word-scroll-thumb{width:8px;background:rgba(0,0,0,.48)}
            """);

        sb.Append(".doc-reading-area{min-height:100%;background:#FFFFFF;overflow-wrap:break-word}");
        // Give short documents a full sheet and let longer documents scroll continuously.
        sb.Append($".doc{{box-sizing:border-box;width:{Number(geometry.Width)}px;min-height:{Number(geometry.Height)}px;" +
            $"padding:{Number(geometry.Top)}px {Number(geometry.Right)}px " +
            $"{Number(geometry.Bottom)}px {Number(geometry.Left)}px;" +
            "margin:0 auto;background:#FFFFFF;overflow-wrap:break-word}");
        sb.Append($"h1,h2,h3,h4,h5,h6{{margin:1.1em 0 .5em;line-height:1.3}}");
        sb.Append($"h1{{font-size:24px}}h2{{font-size:20px}}h3{{font-size:17px}}h4{{font-size:15px}}");
        sb.Append($"p{{margin:.55em 0}}");
        sb.Append($"ul,ol{{margin:.5em 0;padding-left:2em}}");
        sb.Append($"li{{margin:.18em 0}}");
        // v5.7.1: a table may not be wider than the sheet. max-width holds a table Word let run into the
        // margin back inside the paper, and overflow-wrap:anywhere is what makes that hold in a table: an
        // auto-laid-out table is never narrower than the widest thing it cannot break, and break-word - the
        // value .doc carries - does not lower that floor, only anywhere does. Without both the table pushes
        // the page wider than the sheet and the page area grows a horizontal scrollbar along its foot.
        sb.Append($"table{{border-collapse:collapse;margin:.8em 0;font-size:13px;max-width:100%}}");
        sb.Append($"td,th{{border:1px solid {border};padding:5px 10px;overflow-wrap:anywhere}}");
        sb.Append($"thead th,table tr:first-child td{{background:{headerBg};font-weight:600}}");
        sb.Append($"img{{max-width:100%;height:auto;border-radius:6px}}");
        sb.Append(".word-chart{display:block;width:100%;margin:.8em 0}");
        sb.Append(".word-chart>.chart-svg{display:block;width:100%;height:auto}");
        sb.Append(".chart-axis-line{stroke:rgba(0,0,0,.42);stroke-width:1.5}");
        sb.Append(".chart-secondary-axis-line{stroke:rgba(120,80,0,.55);stroke-width:1.5}");
        sb.Append(".chart-secondary-axis{fill:#8A6500}");
        sb.Append(".chart-grid{stroke:rgba(0,0,0,.12);stroke-width:1}");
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
        sb.Append($".error{{color:#C42B1C;padding:24px;font-size:14px}}");

        // v5.7.0: the table of contents. Word stores its entries as hyperlinks to the heading bookmarks,
        // and the page number follows a tab - so the row is a flex line with a dotted leader between.
        sb.Append($"a{{color:{link};text-decoration:none}}a:hover{{text-decoration:underline}}");
        sb.Append(".toc-row{margin:.15em 0;max-width:760px}");
        sb.Append(".toc-row a{display:flex;align-items:baseline;color:inherit}");
        sb.Append(".toc-row a:hover{text-decoration:none}");
        sb.Append(".toc-row a:hover .toc-text{text-decoration:underline}");
        sb.Append(".toc-text{flex:0 1 auto;text-decoration:none}");
        sb.Append(".toc-bold{font-weight:600}");
        sb.Append(".toc-dots{flex:1 1 auto;border-bottom:1px dotted #B4B4B4;margin:0 6px;transform:translateY(-4px)}");
        sb.Append(".toc-page{flex:0 0 auto;font-variant-numeric:tabular-nums}");
        for (var level = 1; level <= 4; level++)
            sb.Append($".toc-l{level}{{padding-left:{(level - 1) * 18}px}}");
    }

    /// <summary>
    /// v5.7.0: the sheet is scaled to the width of the page area, which is what keeps it filling the window
    /// whatever shape that window has - the window itself is asked for the paper's own size (see
    /// Plugin.Prepare), and the scale is never allowed past one, so the measure can only ever be as wide as
    /// Word's rather than as wide as the window. The scrollbar's own width (8 px, as AppendCss sets it) is
    /// taken out of the width the scale is worked from, because the vertical scrollbar is created by the fit
    /// itself: a sheet measured against the width that is about to change would come back a scrollbar's width
    /// too wide. The fit is taken once more after the page has finished laying out (and once on load, for the
    /// pictures that arrive later), so the numbers it uses are the finished page's. The document is one
    /// scroll, so the rail and its own table of contents are a set of anchors: a click is a scroll to the
    /// paragraph they name.
    /// </summary>
    private static string DocumentScript(PageGeometry geometry, IReadOnlyList<OfficeNavEntry> outline) =>
        "<script>" +
        $"var paper={{w:{Number(geometry.Width)}}};" +
        $"var officeNavTargets={JsonSerializer.Serialize(outline.Select(entry => entry.Target).ToArray())};" +
        "var readingArea=document.querySelector('.doc-reading-area');" +
        "var doc=readingArea.firstElementChild;" +
        "function fitPage(){doc.style.zoom=Math.max(1,readingArea.clientWidth)/paper.w;}" +
        "function goTo(id){var el=document.getElementById(id);if(!el)return;" +
        "el.scrollIntoView({behavior:'smooth',block:'start'});}" +
        "document.addEventListener('click',function(e){" +
        "var a=e.target&&e.target.closest?e.target.closest('a[href^=\"#\"]'):null;if(!a)return;" +
        "e.preventDefault();goTo(decodeURIComponent(a.getAttribute('href').slice(1)));});" +
        NavigationScript + OverlayScrollScript + "</script>";

    private const string NavigationScript = """
        (function(){
          const headings = officeNavTargets.map((id,index) => ({index, element:document.getElementById(id)}))
            .filter(item => item.element);
          let positions = null, current = -1, frame = 0;

          function update(){
            frame = 0;
            if (!positions) {
              const offset = scrollY;
              // A Word TOC can reference bookmarks out of document order.
              positions = headings.map(item => ({
                index:item.index, top:item.element.getBoundingClientRect().top + offset
              })).sort((a,b) => a.top - b.top);
            }
            const mark = scrollY + Math.max(80, Math.min(180, innerHeight * .22));
            let low = 0, high = positions.length;
            while (low < high) {
              const mid = Math.floor((low + high) / 2);
              if (positions[mid].top <= mark) low = mid + 1;
              else high = mid;
            }
            const height = document.documentElement.scrollHeight;
            const atEnd = height > innerHeight && innerHeight + scrollY >= height - 2;
            const active = positions[atEnd ? positions.length - 1 : Math.max(0, low - 1)].index;
            if (active === current) return;
            current = active;
            try { chrome.webview.postMessage(JSON.stringify({type:'office-position',index:active})); } catch(e) {}
          }

          function schedule(){
            if (headings.length && !frame) frame = requestAnimationFrame(update);
          }
          function invalidate(){
            positions = null;
            schedule();
          }
          function refit(){
            fitPage();
            invalidate();
          }
          new ResizeObserver(refit).observe(document.body);
          window.addEventListener('load', refit);
          refit();
          if (!headings.length) return;
          window.addEventListener('scroll', schedule, {passive:true});
          window.addEventListener('resize', invalidate);
          new ResizeObserver(invalidate).observe(doc);
          document.addEventListener('load', invalidate, true);
          document.fonts?.addEventListener('loadingdone', invalidate);
        })();
        """;

    private const string OverlayScrollScript = """
        (() => {
          const bar = document.getElementById('ql-word-scrollbar');
          const thumb = document.getElementById('ql-word-scroll-thumb');
          const root = document.scrollingElement;
          let grabOffset = 0;
          let frame = 0;

          function update() {
            frame = 0;
            const max = root.scrollHeight - root.clientHeight;
            bar.hidden = max <= 0;
            if (bar.hidden) return;
            const trackHeight = bar.clientHeight;
            const thumbHeight = Math.min(trackHeight, Math.max(24, trackHeight * root.clientHeight / root.scrollHeight));
            thumb.style.height = thumbHeight + 'px';
            thumb.style.transform = 'translateY(' + (trackHeight - thumbHeight) * root.scrollTop / max + 'px)';
            bar.setAttribute('aria-valuemin', '0');
            bar.setAttribute('aria-valuemax', String(max));
            bar.setAttribute('aria-valuenow', String(Math.round(root.scrollTop)));
          }

          function scheduleUpdate() {
            if (!frame) frame = requestAnimationFrame(update);
          }

          function scrollToPointer(event) {
            const travel = bar.clientHeight - thumb.offsetHeight;
            if (travel <= 0) return;
            const position = event.clientY - bar.getBoundingClientRect().top - grabOffset;
            const max = root.scrollHeight - root.clientHeight;
            window.scrollTo({top: Math.max(0, Math.min(1, position / travel)) * max, behavior: 'instant'});
          }

          bar.addEventListener('pointerdown', event => {
            if (event.button !== 0) return;
            bar.focus({preventScroll: true});
            grabOffset = event.target === thumb
              ? event.clientY - thumb.getBoundingClientRect().top
              : thumb.offsetHeight / 2;
            bar.setPointerCapture(event.pointerId);
            scrollToPointer(event);
            event.preventDefault();
          });
          bar.addEventListener('pointermove', event => {
            if (bar.hasPointerCapture(event.pointerId)) scrollToPointer(event);
          });
          bar.addEventListener('keydown', event => {
            const scroll = root.scrollTop;
            const page = root.clientHeight;
            const positions = {ArrowUp: scroll - 40, ArrowDown: scroll + 40, PageUp: scroll - page,
              PageDown: scroll + page, Home: 0, End: root.scrollHeight};
            if (!Object.hasOwn(positions, event.key)) return;
            window.scrollTo({top: positions[event.key], behavior: 'instant'});
            event.preventDefault();
          });
          window.addEventListener('scroll', scheduleUpdate, {passive: true});
          window.addEventListener('resize', scheduleUpdate);
          new ResizeObserver(scheduleUpdate).observe(readingArea);
          update();
        })();
        """;

    /// <summary>v5.7.0: the white sheet a page is drawn as, in CSS pixels.</summary>
    internal sealed record PageGeometry(double Width, double Height, double Top, double Right, double Bottom, double Left);

    /// <summary>
    /// v5.7.0: the paper of a .docx, read before there is a panel to read it in - the preview window is sized
    /// around the sheet it is about to show (see Plugin.Prepare). The body's section properties are the last
    /// thing in word/document.xml, so the part is streamed past with only its tail kept.
    /// </summary>
    internal static PageGeometry ReadPaperSize(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.GetEntry("word/document.xml");
            if (entry is null)
                return null;

            using var stream = entry.Open();
            var tail = ReadTail(stream, 8192);
            var size = Regex.Match(tail, "<w:pgSz\\b[^>]*>");
            if (!size.Success)
                return null;

            var margin = Regex.Match(tail, "<w:pgMar\\b[^>]*>");
            return Geometry(size.Value, margin.Success ? margin.Value : null);
        }
        catch (Exception e)
        {
            Debug.WriteLine(e.Message);
            return null;
        }
    }

    /// <summary>The last <paramref name="count"/> characters of a stream, without holding the whole part.</summary>
    private static string ReadTail(Stream stream, int count)
    {
        var buffer = new byte[count];
        var filled = 0;
        int read;
        while ((read = stream.Read(buffer, filled, count - filled)) > 0)
        {
            filled += read;
            if (filled < count)
                continue;

            Array.Copy(buffer, count / 2, buffer, 0, count / 2);
            filled = count / 2;
        }

        return Encoding.UTF8.GetString(buffer, 0, filled);
    }

    private static PageGeometry ReadPageGeometry(XDocument document)
    {
        try
        {
            var body = document?.Root?.Element(W + "body");
            var section = body?.Elements(W + "sectPr").LastOrDefault() ??
                          body?.Descendants(W + "pPr").Elements(W + "sectPr").LastOrDefault();
            return Geometry(section?.Element(W + "pgSz")?.ToString(), section?.Element(W + "pgMar")?.ToString());
        }
        catch (Exception e)
        {
            Debug.WriteLine(e.Message);
            return Geometry(null, null);
        }
    }

    /// <summary>
    /// v5.7.0: the sheet a page is drawn as, in CSS pixels, from the section's own paper - A4 with one-inch
    /// margins when the document says nothing usable. A twip is a twentieth of a point and a CSS pixel is
    /// 1/96 inch, so a pixel is fifteen twips.
    /// </summary>
    private static PageGeometry Geometry(string pgSz, string pgMar)
    {
        var fallback = new PageGeometry(794, 1123, 96, 96, 96, 96);
        if (string.IsNullOrEmpty(pgSz))
            return fallback;

        var size = Attributes(pgSz);
        var width = Pixels(Value(size, "w:w"));
        var height = Pixels(Value(size, "w:h"));
        if (width < 200 || width > 4000 || height < 200 || height > 4000)
            return fallback;

        var margin = pgMar is null ? [] : Attributes(pgMar);
        var top = Pixels(Value(margin, "w:top"));
        var right = Pixels(Value(margin, "w:right"));
        var bottom = Pixels(Value(margin, "w:bottom"));
        var left = Pixels(Value(margin, "w:left"));

        return new PageGeometry(
            width, height,
            top > 0 ? top : 96, right > 0 ? right : 96,
            bottom > 0 ? bottom : 96, left > 0 ? left : 96);

        static double Value(Dictionary<string, double> source, string name) =>
            source.TryGetValue(name, out var value) ? value : 0;
    }

    /// <summary>The numeric attributes of a tag such as <c>&lt;w:pgSz w:w="12240" w:h="15840"/&gt;</c>.</summary>
    private static Dictionary<string, double> Attributes(string tag)
    {
        var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (Match match in Regex.Matches(tag, "[\\w:]+=\"(-?\\d+)\""))
        {
            var name = match.Value[..match.Value.IndexOf('=')];
            if (double.TryParse(match.Groups[1].Value, out var value))
                values[name] = value;
        }

        return values;
    }

    private static double Pixels(double twips) => Math.Round(twips / 15d, 2);

    /// <summary>A number the way CSS and JavaScript want it, whatever the machine's decimal separator is.</summary>
    private static string Number(double value) => value.ToString(CultureInfo.InvariantCulture);

    private static string HighlightColor(string name) => name switch
    {
        "yellow" => "#FFFF00",
        "green" => "#00FF00",
        "cyan" => "#00FFFF",
        "magenta" => "#FF00FF",
        "blue" => "#0000FF",
        "red" => "#FF0000",
        "darkBlue" => "#000080",
        "darkCyan" => "#008080",
        "darkGreen" => "#008000",
        "darkMagenta" => "#800080",
        "darkRed" => "#800000",
        "darkYellow" => "#808000",
        "darkGray" => "#808080",
        "lightGray" => "#C0C0C0",
        "black" => "#000000",
        _ => "transparent",
    };
}
