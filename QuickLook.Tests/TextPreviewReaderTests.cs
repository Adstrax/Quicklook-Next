using QuickLook.Plugin.TextViewer;
using System;
using System.IO;
using System.Threading;

namespace QuickLook.Tests;

internal class TextPreviewReaderTests
{
    public void OnlyRewritesOversizedLinesAndKeepsLineBreaks()
    {
        string line = new('x', TextLines.Limit);
        string text = line + "\r\n" + line;
        Assert.True(!TextLines.Truncate(ref text, default), "exact limit");
        string prefix = line[..(TextLines.Limit - TextLines.Marker.Length)];
        text = line + "x\r\nshort\r" + line + "\n" + prefix[..^1] + "😀" + line;
        Assert.True(TextLines.Truncate(ref text, default), "oversized lines");
        Assert.Equal(prefix + TextLines.Marker + "\r\nshort\r" + line + "\n" +
            prefix[..^1] + TextLines.Marker, text, "line endings and surrogate pair");
    }

    public void CapsLargeLogsWithoutReadingPastTheLimit()
    {
        using var log = new MemoryStream(new byte[TextPreviewReader.Limit + 1]);
        var result = TextPreviewReader.Read(log, default);
        Assert.True(result.Truncated, "large log is marked as truncated");
        Assert.Equal(TextPreviewReader.Limit, result.Bytes.Length, "preview length");
        Assert.Equal((long)TextPreviewReader.Limit, log.Position, "no read past the limit");
    }

    public void HandlesShortReadsAndEarlyEndOfFile()
    {
        using var file = new ChangingFile(null);
        var result = TextPreviewReader.Read(file, default);
        Assert.Equal(3, result.Bytes.Length, "no trailing zeroes");
        Assert.Equal((byte)3, result.Bytes[2], "short reads are combined");
        Assert.False(result.Truncated, "file shrank below the limit");
    }

    public void StopsBeforeReadingTheNextChunk()
    {
        using var source = new CancellationTokenSource();
        using var file = new ChangingFile(source);
        Assert.Throws<OperationCanceledException>(() => TextPreviewReader.Read(file, source.Token),
            "superseded preview should stop");
        Assert.Equal(1L, file.Position, "only first chunk was read");
    }

    private sealed class ChangingFile(CancellationTokenSource source) : MemoryStream(new byte[] { 1, 2, 3 })
    {
        public override long Length => 10;

        public override int Read(byte[] buffer, int offset, int count)
        {
            source?.Cancel();
            return base.Read(buffer, offset, Math.Min(count, 1));
        }
    }
}
