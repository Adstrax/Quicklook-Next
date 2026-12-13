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

namespace QuickLook.Plugin.ArchiveViewer.ArchiveFile;

/// <summary>
/// Parses paths that live inside an archive. These paths are not Windows file
/// system paths: archive entries may legally contain characters that Windows
/// rejects, so using <see cref="System.IO.Path"/> here can make one unusual
/// entry hide the rest of an otherwise valid archive.
/// </summary>
internal static class ArchivePath
{
    internal static string Normalize(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return string.Empty;

        // Most entries are already canonical. Avoid splitting and rebuilding
        // their paths on every search, including for ordinary file extensions.
        var canonical = path.Replace('/', '\\');
        if (canonical[0] != '\\' && canonical[^1] != '\\' &&
            !canonical.Contains(@"\\", StringComparison.Ordinal) &&
            canonical != "." && !canonical.StartsWith(@".\", StringComparison.Ordinal) &&
            !canonical.EndsWith(@"\.", StringComparison.Ordinal) &&
            !canonical.Contains(@"\.\", StringComparison.Ordinal))
            return canonical;

        var parts = canonical.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var normalized = new List<string>(parts.Length);
        foreach (var part in parts)
        {
            if (part != ".")
                normalized.Add(part);
        }

        return string.Join('\\', normalized);
    }

    internal static IEnumerable<string> GetAncestorPaths(string path)
    {
        var normalized = Normalize(path);
        if (normalized.Length == 0)
            yield break;

        for (var i = 0; i < normalized.Length; i++)
        {
            if (normalized[i] != '\\')
                continue;

            yield return normalized[..i];
        }

        yield return normalized;
    }

    internal static string GetDirectoryName(string path)
    {
        var normalized = Normalize(path);
        var separator = normalized.LastIndexOf('\\');
        return separator < 0 ? string.Empty : normalized[..separator];
    }

    internal static string GetFileName(string path)
    {
        var normalized = Normalize(path);
        var separator = normalized.LastIndexOf('\\');
        return separator < 0 ? normalized : normalized[(separator + 1)..];
    }
}
