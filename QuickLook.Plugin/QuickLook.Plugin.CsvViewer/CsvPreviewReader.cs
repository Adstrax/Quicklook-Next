using CsvHelper;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using UtfUnknown;

namespace QuickLook.Plugin.CsvViewer;

internal static class CsvPreviewReader
{
    internal static List<string[]> ParseFile(string path, CancellationToken cancellationToken)
    {
        const int limit = 10000;
        cancellationToken.ThrowIfCancellationRequested();
        var rows = new List<string[]>();

        var encoding = CharsetDetector.DetectFromFile(path).Detected?.Encoding ??
                       Encoding.Default;

        using var sr = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite), encoding);

        // Use fixed delimiters for known extensions to avoid mis-detection on small samples.
        var extension = Path.GetExtension(path);
        char? delimiter = extension.Equals(".tsv", StringComparison.OrdinalIgnoreCase)
            ? '\t'
            : extension.Equals(".psv", StringComparison.OrdinalIgnoreCase)
                ? '|'
                : null;

        var options = new CsvReaderOptions
        {
            HasHeader = false,
            Separator = delimiter,
            Encoding = encoding,
        };

        using var parser = CsvReader.Create(sr, options);
        while (parser.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();

            var record = parser.Current;
            if (rows.Count == limit)
            {
                rows.Add([.. Enumerable.Repeat("...", record.FieldCount + 1)]);
                break;
            }

            var row = new string[record.FieldCount + 1];
            row[0] = $"{rows.Count + 1,6}";
            for (int field = 0; field < record.FieldCount; field++)
                row[field + 1] = record.GetString(field);
            rows.Add(row);
        }

        return rows;
    }
}
