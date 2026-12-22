// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Windows;

namespace QuickLook.Plugin.ImageViewer.Webview.Svga;

/// <summary>
/// Reads metadata from SVGA 1.x files: a ZIP archive containing a JSON movie.spec.
/// </summary>
internal static class SvgaV1Reader
{
    public static Size GetSize(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var specBytes = ExtractMovieSpec(stream);
        return ParseSize(specBytes);
    }

    private static byte[] ExtractMovieSpec(Stream svgaFileBuffer)
    {
        svgaFileBuffer.Seek(0, SeekOrigin.Begin);

        using var archive = new ZipArchive(svgaFileBuffer, ZipArchiveMode.Read, leaveOpen: true);

        foreach (var entry in archive.Entries)
        {
            if (entry.Name.Equals("movie.spec", StringComparison.OrdinalIgnoreCase))
                return ReadEntryBytes(entry);
        }

        foreach (var entry in archive.Entries)
        {
            if (entry.Name.EndsWith(".spec", StringComparison.OrdinalIgnoreCase))
                return ReadEntryBytes(entry);
        }

        throw new InvalidDataException("No valid SVGA 1.x data found in ZIP archive.");
    }

    private static byte[] ReadEntryBytes(ZipArchiveEntry entry)
    {
        using var entryStream = entry.Open();
        using var memoryStream = new MemoryStream();
        entryStream.CopyTo(memoryStream);
        return memoryStream.ToArray();
    }

    private static Size ParseSize(byte[] specBytes)
    {
        var json = System.Text.Encoding.UTF8.GetString(specBytes).TrimStart('\uFEFF');
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        if (!root.TryGetProperty("movie", out var movie) ||
            !movie.TryGetProperty("viewBox", out var viewBox) ||
            !TryReadNumber(viewBox, "width", out var width) ||
            !TryReadNumber(viewBox, "height", out var height) ||
            width <= 0d || height <= 0d)
        {
            return Size.Empty;
        }

        return new Size(width, height);
    }

    private static bool TryReadNumber(JsonElement element, string property, out double value)
    {
        value = 0d;
        if (!element.TryGetProperty(property, out var propertyValue))
            return false;

        if (propertyValue.ValueKind == JsonValueKind.Number)
            return propertyValue.TryGetDouble(out value);

        return propertyValue.ValueKind == JsonValueKind.String &&
               double.TryParse(propertyValue.GetString(), NumberStyles.Float,
                   CultureInfo.InvariantCulture, out value);
    }
}
