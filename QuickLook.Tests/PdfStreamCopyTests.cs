using QuickLook.Plugin.PDFViewer;
using System;
using System.IO;
using System.Threading;

namespace QuickLook.Tests;

internal class PdfStreamCopyTests
{
    public void SnapshotStartsAtCurrentPositionAndSurvivesSourceClose()
    {
        using var source = new MemoryStream([1, 2, 3]);
        source.Position = 1;
        using var snapshot = PdfStreamCopy.Read(source, CancellationToken.None);
        source.Dispose();
        Assert.Equal(2L, snapshot.Length, "remaining bytes");
        Assert.Equal(2, snapshot.ReadByte(), "ready for parser");
    }

    public void SwitchingStopsLargeCopyBetweenChunks()
    {
        using var stop = new CancellationTokenSource();
        using var input = new CancelAfterRead(stop);
        Assert.Throws<OperationCanceledException>(() => PdfStreamCopy.Read(input, stop.Token),
            "do not pass partial input to parser");
        Assert.True(input.Position > 0 && input.Position < input.Length, "remaining chunks skipped");
    }

    public void TruncationCannotPublishIncompleteSnapshot()
    {
        using var source = new TruncatedStream();
        Assert.Throws<EndOfStreamException>(() => PdfStreamCopy.Read(source, CancellationToken.None),
            "file shrank during copy");
    }

    private sealed class TruncatedStream : MemoryStream
    {
        public override long Length => 20;
    }

    private sealed class CancelAfterRead(CancellationTokenSource stop) : MemoryStream(new byte[512 * 1024])
    {
        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = base.Read(buffer, offset, count);
            stop.Cancel();
            return read;
        }
    }
}
