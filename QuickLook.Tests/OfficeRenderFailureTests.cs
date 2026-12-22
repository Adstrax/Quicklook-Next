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

internal class OfficeRenderFailureTests : SettingsFixture
{
    public void DamagedWordPackageReportsAFailureAndOwnsItsFolder()
    {
        var path = Path.Combine(Root, "damaged.docx");
        File.WriteAllText(path, "not a ZIP package");
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = DocxToHtml.Convert(path, imageFolder, "test.local");

            Assert.NotNull(content.RenderError, "the panel receives the parser failure");
            Assert.Equal(imageFolder, content.ImageFolder,
                "the failed render keeps ownership of any partially written pictures");
            Assert.True(content.Html.Contains("cannot be read", StringComparison.Ordinal),
                "the fallback HTML still explains the failure");
            Assert.True(content.Html.Contains("damaged.docx", StringComparison.Ordinal),
                "the Word failure page names the failing file");
            Assert.True(content.Html.Contains("background:#FFFFFF", StringComparison.Ordinal),
                "the Word failure page has an opaque paper background");
            Assert.True(content.Html.Contains("align-items:center", StringComparison.Ordinal),
                "the Word failure page is centered");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void DamagedPresentationCanUseTheNativeFallback()
    {
        var path = Path.Combine(Root, "damaged.pptx");
        File.WriteAllText(path, "not a ZIP package");
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = PptxToHtml.Convert(path, imageFolder, "test.local");

            Assert.NotNull(content.RenderError,
                "the presentation panel can see that self-rendering failed");
            Assert.Equal(imageFolder, content.ImageFolder,
                "the failed render keeps ownership of any partially written pictures");
            Assert.True(content.Html.Contains("background:#F3F3F3", StringComparison.Ordinal),
                "the presentation failure page has an opaque light desk background");
            Assert.True(content.Html.Contains("damaged.pptx", StringComparison.Ordinal),
                "the presentation failure page names the failing file");
            Assert.True(content.Html.Contains("justify-content:center", StringComparison.Ordinal),
                "the presentation failure page is centered");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void AMissingWordMainPartReportsTheExactPart()
    {
        var path = Path.Combine(Root, "missing-document.docx");
        WriteZip(path, "docProps/core.xml", "<coreProperties/>");
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = DocxToHtml.Convert(path, imageFolder, "test.local");

            Assert.Equal(
                "word/document.xml is missing.",
                content.RenderError?.GetBaseException().Message,
                "the reader is told which Word package part is absent");
            Assert.True(
                content.Html.Contains(
                    "<div class=\"title\">Not a valid Word document: missing-document.docx.</div>",
                    StringComparison.Ordinal),
                "the title and detail are not duplicated");
            Assert.Equal(
                1,
                CountOccurrences(content.Html, "word/document.xml is missing."),
                "the missing part appears once on the page");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void AMissingPresentationMainPartReportsTheExactPart()
    {
        var path = Path.Combine(Root, "missing-presentation.pptx");
        WriteZip(path, "docProps/core.xml", "<coreProperties/>");
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = PptxToHtml.Convert(path, imageFolder, "test.local");

            Assert.Equal(
                "ppt/presentation.xml is missing.",
                content.RenderError?.GetBaseException().Message,
                "the reader is told which presentation package part is absent");
            Assert.True(
                content.Html.Contains(
                    "<div class=\"title\">Not a valid PowerPoint presentation: missing-presentation.pptx.</div>",
                    StringComparison.Ordinal),
                "the title and detail are not duplicated");
            Assert.Equal(
                1,
                CountOccurrences(content.Html, "ppt/presentation.xml is missing."),
                "the missing part appears once on the page");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void ATruncatedWordPackageReportsARecoverableFailure()
    {
        var path = Path.Combine(Root, "truncated.docx");
        WriteTruncatedZip(path, "word/document.xml", "<w:document/>");
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = DocxToHtml.Convert(path, imageFolder, "test.local");

            Assert.NotNull(content.RenderError, "a truncated ZIP is not treated as a rendered document");
            Assert.True(content.Html.Contains("background:#FFFFFF", StringComparison.Ordinal),
                "the truncated Word page keeps the opaque paper background");
            Assert.True(content.Html.Contains("align-items:center", StringComparison.Ordinal),
                "the truncated Word error is centered");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void ATruncatedPresentationPackageReportsARecoverableFailure()
    {
        var path = Path.Combine(Root, "truncated.pptx");
        WriteTruncatedZip(path, "ppt/presentation.xml", "<p:presentation/>");
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = PptxToHtml.Convert(path, imageFolder, "test.local");

            Assert.NotNull(content.RenderError, "a truncated ZIP can still reach native fallback");
            Assert.True(content.Html.Contains("background:#F3F3F3", StringComparison.Ordinal),
                "the truncated presentation page keeps an opaque light desk");
            Assert.True(content.Html.Contains("justify-content:center", StringComparison.Ordinal),
                "the truncated presentation error is centered");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void AWordDocumentWithAMissingPictureStillRendersItsText()
    {
        var path = Path.Combine(Root, "missing-picture.docx");
        WriteWordWithoutPicture(path);
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = DocxToHtml.Convert(path, imageFolder, "test.local");

            Assert.Null(content.RenderError, "one missing picture does not fail the document");
            Assert.True(content.Html.Contains(">Readable text<", StringComparison.Ordinal),
                "the remaining Word content is still rendered");
            Assert.Equal(0, Directory.GetFiles(imageFolder).Length,
                "a missing package entry produces no broken picture file");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void APresentationWithAMissingPictureStillRendersItsSlide()
    {
        var path = Path.Combine(Root, "missing-picture.pptx");
        WritePresentationWithoutPicture(path);
        var imageFolder = OfficeImageStore.CreateFolder();

        try
        {
            var content = PptxToHtml.Convert(path, imageFolder, "test.local");

            Assert.Null(content.RenderError, "one missing picture does not fail the deck");
            Assert.True(content.Html.Contains(">Readable slide<", StringComparison.Ordinal),
                "the slide text is still rendered");
            Assert.Equal(0, Directory.GetFiles(imageFolder).Length,
                "a missing package entry produces no broken picture file");
        }
        finally
        {
            OfficeImageStore.Cleanup(imageFolder);
        }
    }

    public void ImageReadingRejectsDeclaredAndActualOversizedData()
    {
        var bytes = new byte[32];

        Assert.Null(
            OfficeImageStore.ReadBounded(new MemoryStream(bytes), declaredLength: 32, maxBytes: 16),
            "a declared size over the limit is rejected before reading");
        Assert.Null(
            OfficeImageStore.ReadBounded(new MemoryStream(bytes), declaredLength: 8, maxBytes: 16),
            "an entry that exceeds its declared size is stopped while streaming");

        var accepted = OfficeImageStore.ReadBounded(
            new MemoryStream(bytes, 0, 8),
            declaredLength: 8,
            maxBytes: 16);
        Assert.Equal(8, accepted?.Length ?? 0, "a normally bounded picture is retained");
    }

    private static void WriteWordWithoutPicture(string path)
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
                <w:p><w:r><w:t>Readable text</w:t></w:r></w:p>
                <w:p><w:r><w:drawing><wp:inline>
                  <a:graphic><a:graphicData>
                    <pic:pic><pic:blipFill><a:blip r:embed="rId1"/></pic:blipFill></pic:pic>
                  </a:graphicData></a:graphic>
                </wp:inline></w:drawing></w:r></w:p>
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
              <Relationship
                  Id="rId1"
                  Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"
                  Target="media/missing.png"/>
            </Relationships>
            """);
    }

    private static void WritePresentationWithoutPicture(string path)
    {
        using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);
        Add(
            archive,
            "ppt/presentation.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <p:presentation
                xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
                xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <p:sldSz cx="12192000" cy="6858000"/>
              <p:sldIdLst><p:sldId id="256" r:id="rId1"/></p:sldIdLst>
            </p:presentation>
            """);
        Add(
            archive,
            "ppt/_rels/presentation.xml.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship
                  Id="rId1"
                  Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/slide"
                  Target="slides/slide1.xml"/>
            </Relationships>
            """);
        Add(
            archive,
            "ppt/slides/slide1.xml",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <p:sld
                xmlns:p="http://schemas.openxmlformats.org/presentationml/2006/main"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main"
                xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <p:cSld><p:spTree>
                <p:sp>
                  <p:nvSpPr><p:cNvPr id="2" name="Text"/><p:cNvSpPr/><p:nvPr/></p:nvSpPr>
                  <p:spPr>
                    <a:xfrm><a:off x="0" y="0"/><a:ext cx="3000000" cy="1000000"/></a:xfrm>
                  </p:spPr>
                  <p:txBody><a:bodyPr/><a:p><a:r><a:t>Readable slide</a:t></a:r></a:p></p:txBody>
                </p:sp>
                <p:pic>
                  <p:nvPicPr><p:cNvPr id="3" name="Missing"/><p:cNvPicPr/><p:nvPr/></p:nvPicPr>
                  <p:blipFill><a:blip r:embed="rId1"/></p:blipFill>
                  <p:spPr>
                    <a:xfrm><a:off x="3000000" y="0"/><a:ext cx="1000000" cy="1000000"/></a:xfrm>
                  </p:spPr>
                </p:pic>
              </p:spTree></p:cSld>
            </p:sld>
            """);
        Add(
            archive,
            "ppt/slides/_rels/slide1.xml.rels",
            """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship
                  Id="rId1"
                  Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/image"
                  Target="../media/missing.png"/>
            </Relationships>
            """);
    }

    private static void Add(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name);
        using var stream = entry.Open();
        using var writer = new StreamWriter(stream, new UTF8Encoding(false));
        writer.Write(content);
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

    private static int CountOccurrences(string value, string search)
    {
        var count = 0;
        var offset = 0;
        while ((offset = value.IndexOf(search, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += search.Length;
        }

        return count;
    }
}
