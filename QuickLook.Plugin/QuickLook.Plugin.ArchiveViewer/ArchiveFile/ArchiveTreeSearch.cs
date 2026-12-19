// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <http://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using System.Threading;

namespace QuickLook.Plugin.ArchiveViewer.ArchiveFile;

internal static class ArchiveTreeSearch
{
    public static (List<ArchiveFileEntry> Results, List<ArchiveFileEntry> Matches) Search(
        IEnumerable<ArchiveFileEntry> entries,
        string query,
        CancellationToken cancellationToken = default)
    {
        var results = new List<ArchiveFileEntry>();
        var navigation = new List<ArchiveFileEntry>();
        var terms = ParseTerms(query);
        if (terms.Length == 0)
            return (results, navigation);

        for (var i = 0; i < terms.Length; i++)
            terms[i] = terms[i].Replace('/', '\\');

        // Walk in display order. Keep only the current path and its already
        // copied prefix, so unmatched subtrees need no result objects.
        var path = new List<(ArchiveFileEntry Source, int NextChild)>();
        var copies = new List<ArchiveFileEntry>();
        var hasFiles = false;
        foreach (var root in entries)
        {
            path.Add((root, -1));
            while (path.Count > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int depth = path.Count - 1;
                var (source, next) = path[depth];
                if (next == -1)
                {
                    next = 0;
                    if (Matches(source, terms))
                    {
                        while (copies.Count < path.Count)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            var parent = copies.Count == 0 ? null : copies[^1];
                            var copy = Copy(path[copies.Count].Source, parent, query);
                            if (parent == null)
                                results.Add(copy);
                            else
                                parent.IsExpanded = true;
                            copies.Add(copy);
                        }

                        var match = copies[^1];
                        match.IsSearchMatch = true;
                        // Folders are navigation targets only for folder-only results.
                        if (!hasFiles && !match.IsFolder)
                        {
                            navigation.Clear();
                            hasFiles = true;
                        }
                        if (!hasFiles || !match.IsFolder)
                            navigation.Add(match);
                    }
                }

                if (next < source.ChildEntries.Count)
                {
                    path[depth] = (source, next + 1);
                    path.Add((source.ChildEntries[next], -1));
                }
                else
                {
                    path.RemoveAt(depth);
                    if (copies.Count > depth)
                        copies.RemoveAt(depth);
                }
            }
        }
        return (results, navigation);
    }

    private static ArchiveFileEntry Copy(ArchiveFileEntry source, ArchiveFileEntry parent, string query)
        => new(source.Name, source.IsFolder, parent, source.ArchivePath)
        {
            Encrypted = source.Encrypted,
            Size = source.Size,
            ModifiedDate = source.ModifiedDate,
            SearchQuery = query
        };

    internal static string[] ParseTerms(string query)
    {
        return string.IsNullOrWhiteSpace(query)
            ? []
            : query.Split(
                [' ', '\t', '\r', '\n'],
                StringSplitOptions.RemoveEmptyEntries);
    }

    private static bool Matches(ArchiveFileEntry entry, string[] terms)
    {
        var name = entry.Name ?? string.Empty;
        string path = null;
        foreach (var term in terms)
        {
            if (name.Contains(term, StringComparison.OrdinalIgnoreCase))
                continue;

            path ??= ArchivePath.Normalize(entry.ArchivePath);
            if (!path.Contains(term, StringComparison.OrdinalIgnoreCase))
                return false;
        }

        return true;
    }
}
