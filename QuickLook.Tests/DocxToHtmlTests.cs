// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLook.Plugin.ArchiveViewer.ArchiveFile;
using QuickLook.Plugin.OfficeViewer;
using System;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace QuickLook.Tests;

/// <summary>
/// Word relationship targets are ZIP package paths. They must be looked up with
/// forward slashes, including after a document has been extracted from an archive.
/// </summary>
internal class DocxToHtmlTests : SettingsFixture
{
    public void EmbeddedPictureIsRendered()
    {
        var path = Path.Combine(Root, "picture.docx");
        WriteDocument(path, "media/image1.png");

        AssertPictureIsRendered(path);
    }

    public void PictureInAnArchiveContainedWordIsRendered()
    {
        var wordPath = Path.Combine(Root, "source.docx");
        var archivePath = Path.Combine(Root, "documents.zip");
        WriteDocument(wordPath, "media/image1.png");

        using (var archive = ZipFile.Open(archivePath, ZipArchiveMode.Create))
            archive.CreateEntryFromFile(wordPath, "nested/report.docx");

        var extracted = ArchiveEntryExtractor.Extract(
            archivePath,
            @"nested\report.docx");

        try
        {
            Assert.True(
                extracted.FilePath.EndsWith(".docx", StringComparison.OrdinalIgnoreCase),
                "the archive entry keeps the extension the Office viewer matches");
            AssertPictureIsRendered(extracted.FilePath);
        }
        finally
        {
            ArchiveEntryExtractor.TryDeleteDirectory(extracted.TemporaryDirectory);
        }
    }

    public void HeadingWithoutBookmarkGetsAScrollTrackingTarget()
    {
        var path = Path.Combine(Root, "heading.docx");
        WriteHeadingDocument(path);
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = DocxToHtml.Convert(path, imageFolder, "test.local");

            Assert.Equal(1, content.Navigation.Count, "the heading appears in the floating outline");
            Assert.Equal("Introduction", content.Navigation[0].Label, "the row uses the heading text");
            Assert.Equal("h1", content.Navigation[0].Target, "the heading receives a generated target id");
            Assert.True(content.Html.Contains("<h1 id=\"h1\"", StringComparison.Ordinal),
                "the generated target id is emitted on the heading");
            Assert.True(content.Html.Contains("var officeNavTargets=[\"h1\"]", StringComparison.Ordinal),
                "the page watches the heading while the reader scrolls");
            Assert.True(content.Html.Contains("type:'office-position'", StringComparison.Ordinal),
                "the current heading is reported without asking the page to scroll");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void PaperUsesDocumentDimensionsOrDefaultsToA4()
    {
        foreach (var (name, section, dimensions) in new[]
        {
            ("A3", """<w:sectPr><w:pgSz w:w="16845" w:h="23805"/></w:sectPr>""",
                "width:1123px;min-height:1587px;"),
            ("A4 fallback", string.Empty, "width:794px;min-height:1123px;"),
        })
        {
            var path = Path.Combine(Root, name + ".docx");
            using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
            {
                Add(archive, "word/document.xml",
                    $"""
                    <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                      <w:body><w:p><w:r><w:t>Paper sample</w:t></w:r></w:p>{section}</w:body>
                    </w:document>
                    """);
            }

            var imageFolder = OfficeImageStore.CreateFolder();
            try
            {
                var content = DocxToHtml.Convert(path, imageFolder, "test.local");
                Assert.True(content.Html.Contains(".doc{box-sizing:border-box;" + dimensions,
                    StringComparison.Ordinal), $"the preview uses the {name} paper dimensions");
                Assert.True(content.Html.Contains(".doc-reading-area{min-height:100%;background:#FFFFFF",
                    StringComparison.Ordinal) &&
                    content.Html.Contains("Math.max(1,readingArea.clientWidth)/paper.w", StringComparison.Ordinal),
                    "the paper fits the dedicated reading area and the white surface covers the entire pane");
                Assert.True(content.Html.Contains("html::-webkit-scrollbar{display:none}", StringComparison.Ordinal) &&
                    content.Html.Contains("#ql-word-scrollbar{position:fixed", StringComparison.Ordinal),
                    "the document scrollbar overlays the reading area without reserving width");
                Assert.True(content.Html.Contains("body:not(:has(> #ql-word-layout-ready)){visibility:hidden}",
                    StringComparison.Ordinal) &&
                    content.Html.Contains("</script><span id=\"ql-word-layout-ready\" hidden>", StringComparison.Ordinal),
                    "the document becomes visible after its first layout script runs");
            }
            finally
            {
                OfficeImageStore.Cleanup(imageFolder);
            }
        }
    }

    public void OutlineUsesWordLevelsAndLinksEachHeadingOnce()
    {
        var path = Path.Combine(Root, "outline.docx");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Add(archive, "word/document.xml",
                """
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body>
                    <w:sdt><w:sdtContent>
                      <w:p><w:pPr><w:pStyle w:val="TOC2"/></w:pPr><w:r><w:t>Section</w:t><w:tab/><w:t>1</w:t></w:r></w:p>
                    </w:sdtContent></w:sdt>
                    <w:p><w:pPr><w:pStyle w:val="Heading1"/></w:pPr><w:r><w:t>Chapter</w:t></w:r></w:p>
                    <w:p><w:pPr><w:outlineLvl w:val="1"/><w:numPr><w:numId w:val="1"/></w:numPr></w:pPr><w:r><w:t>Section</w:t></w:r></w:p>
                    <w:p><w:pPr><w:pStyle w:val="CustomChild"/></w:pPr><w:r><w:t>Subsection</w:t></w:r></w:p>
                    <w:p><w:pPr><w:pStyle w:val="Heading1"/><w:outlineLvl w:val="9"/></w:pPr><w:r><w:t>Body text</w:t></w:r></w:p>
                  </w:body>
                </w:document>
                """);
            Add(archive, "word/styles.xml",
                """
                <w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:style w:type="paragraph" w:styleId="CustomChild"><w:basedOn w:val="CustomBase"/></w:style>
                  <w:style w:type="paragraph" w:styleId="CustomBase"><w:pPr><w:outlineLvl w:val="2"/></w:pPr></w:style>
                </w:styles>
                """);
        }

        var imageFolder = OfficeImageStore.CreateFolder();
        try
        {
            var content = DocxToHtml.Convert(path, imageFolder, "test.local");
            Assert.Equal(3, content.Navigation.Count, "the TOC entry shares its heading's navigation row");
            Assert.Equal(new OfficeNavEntry("Section", "nav-2", 1), content.Navigation[1],
                "a numbered heading uses its explicit level and keeps the TOC link");
            Assert.Equal(new OfficeNavEntry("Subsection", "h2", 2), content.Navigation[2],
                "a custom style inherits its outline level");
            Assert.True(content.Html.Contains("<h2 id=\"nav-2\"", StringComparison.Ordinal),
                "the numbered heading receives a scroll target");
            Assert.True(content.Html.Contains("href=\"#nav-2\"", StringComparison.Ordinal),
                "the table of contents links to the section");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void ParagraphLayoutCombinesDirectFormattingAndInheritedStyles()
    {
        var path = Path.Combine(Root, "paragraph-layout.docx");
        using (var archive = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Add(archive, "word/document.xml",
                """
                <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:body>
                    <w:p><w:pPr><w:pStyle w:val="Child"/><w:spacing w:after="0"/><w:ind w:firstLineChars="200" w:start="0"/></w:pPr><w:r><w:t>Styled paragraph</w:t></w:r></w:p>
                    <w:p><w:r><w:t>Default paragraph</w:t></w:r></w:p>
                  </w:body>
                </w:document>
                """);
            Add(archive, "word/styles.xml",
                """
                <w:styles xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
                  <w:docDefaults><w:pPrDefault><w:pPr><w:spacing w:before="120"/></w:pPr></w:pPrDefault></w:docDefaults>
                  <w:style w:type="paragraph" w:styleId="Normal" w:default="1"><w:pPr><w:jc w:val="left"/></w:pPr></w:style>
                  <w:style w:type="paragraph" w:styleId="Child"><w:basedOn w:val="Base"/></w:style>
                  <w:style w:type="paragraph" w:styleId="Base"><w:pPr><w:jc w:val="both"/><w:spacing w:after="160" w:line="360" w:lineRule="auto"/><w:ind w:left="480" w:right="200" w:hanging="120"/></w:pPr></w:style>
                </w:styles>
                """);
        }

        var imageFolder = OfficeImageStore.CreateFolder();
        try
        {
            var content = DocxToHtml.Convert(path, imageFolder, "test.local");
            Assert.True(content.Html.Contains(
                "<p style=\"text-align:justify;margin-top:6pt;margin-bottom:0pt;line-height:1.5;" +
                "margin-inline-start:0pt;margin-inline-end:10pt;text-indent:2em;\"><span>Styled paragraph</span></p>",
                StringComparison.Ordinal), "direct formatting overrides inherited values while retaining other settings");
            Assert.True(content.Html.Contains(
                "<p style=\"text-align:left;margin-top:6pt;\"><span>Default paragraph</span></p>", StringComparison.Ordinal),
                "unstyled paragraphs use the default style and document defaults");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void EmbeddedChartIsRenderedWithTheSharedChartRenderer()
    {
        var path = Path.Combine(Root, "chart.docx");
        WriteChartDocument(path);
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = DocxToHtml.Convert(path, imageFolder, "test.local");

            Assert.True(
                content.Html.Contains("class=\"word-chart\"", StringComparison.Ordinal),
                "the chart is contained by the Word chart block");
            Assert.True(
                content.Html.Contains("data-chart-kind=\"column\"", StringComparison.Ordinal),
                "the Word chart part is rendered through the shared renderer");
            Assert.True(
                content.Html.Contains(">Quarterly result<", StringComparison.Ordinal),
                "the chart title is retained");
            Assert.False(
                content.Html.Contains("This Word document cannot be read", StringComparison.Ordinal),
                "a valid chart does not turn the document into an error page");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    private static void AssertPictureIsRendered(string path)
    {
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = DocxToHtml.Convert(path, imageFolder, "test.local");
            var picture = Path.Combine(imageFolder, "img0.png");

            Assert.True(File.Exists(picture), "the embedded picture is written beside the page");
            Assert.True(
                content.Html.Contains(
                    "src=\"https://test.local/img0.png\"",
                    StringComparison.Ordinal),
                "the page points at the extracted picture");
            Assert.False(
                content.Html.Contains("This Word document cannot be read", StringComparison.Ordinal),
                "the document is converted without an error page");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    private static void WriteDocument(string path, string imageTarget)
    {
        using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);

        Add(
            archive,
            "word/document.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document
                xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"
                xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                xmlns:pic="http://schemas.openxmlformats.org/drawingml/2006/picture">
              <w:body>
                <w:p>
                  <w:r>
                    <w:drawing>
                      <wp:inline>
                        <wp:extent cx="914400" cy="914400"/>
                        <a:graphic>
                          <a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/picture">
                            <pic:pic>
                              <pic:blipFill>
                                <a:blip r:embed="rId1"/>
                              </pic:blipFill>
                            </pic:pic>
                          </a:graphicData>
                        </a:graphic>
                      </wp:inline>
                    </w:drawing>
                  </w:r>
                </w:p>
                <w:sectPr>
                  <w:pgSz w:w="12240" w:h="15840"/>
                </w:sectPr>
              </w:body>
            </w:document>
            """);
        Add(
            archive,
            "word/_rels/document.xml.rels",
            $$"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship
                  Id="rId1"
                  Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"
                  Target="{{imageTarget}}"/>
            </Relationships>
            """);

        var picture = Convert.FromBase64String(
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNk+A8AAQUBAScY42YAAAAASUVORK5CYII=");
        Add(archive, "word/media/image1.png", picture);
    }

    private static void WriteHeadingDocument(string path)
    {
        using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);

        Add(
            archive,
            "word/document.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">
              <w:body>
                <w:p>
                  <w:pPr><w:pStyle w:val="Heading1"/></w:pPr>
                  <w:r><w:t>Introduction</w:t></w:r>
                </w:p>
                <w:sectPr><w:pgSz w:w="12240" w:h="15840"/></w:sectPr>
              </w:body>
            </w:document>
            """);
    }

    private static void WriteChartDocument(string path)
    {
        using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);

        Add(
            archive,
            "word/document.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <w:document
                xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"
                xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"
                xmlns:wp="http://schemas.openxmlformats.org/drawingml/2006/wordprocessingDrawing"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart">
              <w:body>
                <w:p><w:r><w:t>Chart preview</w:t></w:r></w:p>
                <w:p>
                  <w:r>
                    <w:drawing>
                      <wp:inline>
                        <wp:extent cx="6096000" cy="3429000"/>
                        <a:graphic>
                          <a:graphicData uri="http://schemas.openxmlformats.org/drawingml/2006/chart">
                            <c:chart r:id="rId1"/>
                          </a:graphicData>
                        </a:graphic>
                      </wp:inline>
                    </w:drawing>
                  </w:r>
                </w:p>
                <w:sectPr><w:pgSz w:w="12240" w:h="15840"/></w:sectPr>
              </w:body>
            </w:document>
            """);
        Add(
            archive,
            "word/_rels/document.xml.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1"
                  Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/chart"
                  Target="charts/chart1.xml"/>
            </Relationships>
            """);
        Add(
            archive,
            "word/charts/chart1.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart>
                <c:title><c:tx><c:rich><a:bodyPr/>
                  <a:p><a:r><a:t>Quarterly result</a:t></a:r></a:p>
                </c:rich></c:tx></c:title>
                <c:plotArea><c:barChart>
                  <c:barDir val="col"/><c:grouping val="clustered"/>
                  <c:ser>
                    <c:tx><c:strRef><c:strCache>
                      <c:pt idx="0"><c:v>Revenue</c:v></c:pt>
                    </c:strCache></c:strRef></c:tx>
                    <c:cat><c:strLit>
                      <c:pt idx="0"><c:v>Q1</c:v></c:pt>
                      <c:pt idx="1"><c:v>Q2</c:v></c:pt>
                    </c:strLit></c:cat>
                    <c:val><c:numLit>
                      <c:pt idx="0"><c:v>10</c:v></c:pt>
                      <c:pt idx="1"><c:v>14</c:v></c:pt>
                    </c:numLit></c:val>
                  </c:ser>
                </c:barChart></c:plotArea>
              </c:chart>
            </c:chartSpace>
            """);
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
}
