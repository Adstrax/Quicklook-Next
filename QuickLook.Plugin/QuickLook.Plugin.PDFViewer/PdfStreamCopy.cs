using System;
using System.IO;
using System.Threading;

namespace QuickLook.Plugin.PDFViewer;

internal static class PdfStreamCopy
{
    // Read directly into the owned snapshot, checking cancellation between chunks.
    internal static MemoryStream Read(Stream input, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int length = checked((int)(input.Length - input.Position));
        var bytes = GC.AllocateUninitializedArray<byte>(length);
        int offset = 0;
        while (offset < length)
        {
            token.ThrowIfCancellationRequested();
            int read = input.Read(bytes, offset, Math.Min(length - offset, 128 * 1024));
            if (read == 0)
                throw new EndOfStreamException();
            offset += read;
        }
        token.ThrowIfCancellationRequested();
        return new MemoryStream(bytes, writable: false);
    }
}
