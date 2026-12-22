using System;
using System.Collections.Generic;
using System.Threading;

namespace QuickLook.Plugin.CsvViewer;

internal static class CsvSearch
{
    // Rows are immutable after parsing. Keep matches in grid order so the same
    // list supports both next/previous navigation and binary-search highlighting.
    internal static List<(int RowIndex, int ColumnIndex)> Find(
        IReadOnlyList<string[]> rows, int columnCount, string query, bool matchCase,
        CancellationToken cancellation)
    {
        var matches = new List<(int, int)>();
        if (string.IsNullOrEmpty(query))
            return matches;

        var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        for (int r = 0; r < rows.Count; r++)
        {
            cancellation.ThrowIfCancellationRequested();
            var row = rows[r];
            // Column zero is the generated row number, not file data.
            for (int c = 1; c < Math.Min(row.Length, columnCount); c++)
            {
                if (row[c]?.Contains(query, comparison) == true)
                    matches.Add((r, c));
            }
        }
        return matches;
    }
}
