// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLook.Plugin.ImageViewer.Webview.Svga;
using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;

namespace QuickLook.Tests;

internal sealed class SvgaSupportTests
{
    public void AZipArchiveIsDetectedAsVersionOne()
    {
        using var stream = new MemoryStream([0x50, 0x4B, 0x03, 0x04, 0x00]);

        Assert.Equal(SvgaVersion.V1, SvgaDetector.Detect(stream), "ZIP header identifies SVGA 1.x");
    }

    public void ARawArchiveIsDetectedAsVersionTwo()
    {
        using var stream = new MemoryStream([0x78, 0x9C, 0x00]);

        Assert.Equal(SvgaVersion.V2, SvgaDetector.Detect(stream), "zlib header identifies SVGA 2.x");
    }

    public void DetectionRestoresTheCallersStreamPosition()
    {
        using var stream = new MemoryStream([0x50, 0x4B, 0x03, 0x04, 0x00]);
        stream.Position = 3;

        _ = SvgaDetector.Detect(stream);

        Assert.Equal(3L, stream.Position, "version probing must not consume the stream");
    }

    public void MovieSpecProvidesTheVersionOneCanvasSize()
    {
        var path = CreateArchive(
            "movie.spec",
            """{"movie":{"viewBox":{"width":320,"height":180}}}""");

        try
        {
            var size = SvgaV1Reader.GetSize(path);

            Assert.Equal(new Size(320, 180), size, "the movie.spec viewBox is the preview size");
        }
        finally
        {
            File.Delete(path);
        }
    }

    public void MovieSpecWinsOverOtherSpecEntries()
    {
        var path = CreateArchive(
            "other.spec",
            """{"movie":{"viewBox":{"width":10,"height":10}}}""",
            "movie.spec",
            """{"movie":{"viewBox":{"width":"640.5","height":"360.25"}}}""");

        try
        {
            var size = SvgaV1Reader.GetSize(path);

            Assert.Equal(new Size(640.5, 360.25), size,
                "movie.spec is preferred even when JSON numbers are stored as strings");
        }
        finally
        {
            File.Delete(path);
        }
    }

    public void AVersionOneArchiveWithoutSpecIsRejected()
    {
        var path = CreateArchive("readme.txt", "not a movie");

        try
        {
            Assert.Throws<InvalidDataException>(
                () => SvgaV1Reader.GetSize(path),
                "an unrelated ZIP is not an SVGA 1.x animation");
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static string CreateArchive(params string[] entries)
    {
        var path = Path.Combine(Path.GetTempPath(), $"QuickLook-Svga-{Guid.NewGuid():N}.svga");

        using var file = File.Create(path);
        using var archive = new ZipArchive(file, ZipArchiveMode.Create);

        for (var i = 0; i < entries.Length; i += 2)
        {
            var entry = archive.CreateEntry(entries[i]);
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
            writer.Write(entries[i + 1]);
        }

        return path;
    }
}
