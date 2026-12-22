using System;
using System.IO;
using System.Threading;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("QuickLook.Tests")]

namespace QuickLook.Plugin.TextViewer;

internal static class TextPreviewReader
{
    internal const int Limit = 5 * 1024 * 1024;

    internal static (byte[] Bytes, bool Truncated) Read(Stream stream, CancellationToken request)
    {
        request.ThrowIfCancellationRequested();
        // Snapshot the length so a growing log cannot extend this preview indefinitely.
        long length = stream.Length;
        var bytes = new byte[(int)Math.Min(length, Limit)];
        int offset = 0;
        while (offset < bytes.Length)
        {
            request.ThrowIfCancellationRequested();
            int read = stream.Read(bytes, offset, Math.Min(64 * 1024, bytes.Length - offset));
            if (read == 0)
            {
                // The file was shortened while open. Do not decode trailing zeroes.
                Array.Resize(ref bytes, offset);
                return (bytes, false);
            }
            offset += read;
        }
        return (bytes, length > Limit);
    }
}
