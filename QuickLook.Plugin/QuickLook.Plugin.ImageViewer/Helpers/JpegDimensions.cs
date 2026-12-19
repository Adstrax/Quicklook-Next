using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;

namespace QuickLook.Plugin.ImageViewer.Helpers;

// A dimension hint only. Integrity checks and the actual decoder still run.
internal static class JpegDimensions
{
    private const int Limit = 65536;
    internal static uint Read(string path)
    {
        if (Path.GetExtension(path).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".jfif"))
            return 0;
        const int block = 4096;
        var buffer = ArrayPool<byte>.Shared.Rent(block);
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            int count = file.ReadAtLeast(buffer.AsSpan(0, block), block, false);
            if (count < 2 || buffer[0] != 255 || buffer[1] != 216) return 0;
            for (int attempt = 0; attempt < Limit / block; attempt++)
            {
                uint size = Parse(buffer.AsSpan(0, count));
                if (size != 0) return size;
                // Skip only complete, length-prefixed metadata segments. Phones
                // may store several hundred KiB of APP payload before the SOF.
                int offset = 2;
                while (offset + 4 <= count && buffer[offset] == 255 &&
                       buffer[offset + 1] is >= 0xE0 and <= 0xEF or 0xFE)
                {
                    var length = BinaryPrimitives.ReadUInt16BigEndian(buffer.AsSpan(offset + 2));
                    if (length < 2) return 0;
                    offset += 2 + length;
                }
                if (offset < count || attempt == Limit / block - 1) return 0;
                file.Seek(offset - count, SeekOrigin.Current);
                // Keep SOI as the prefix of each new window.
                count = 2 + file.ReadAtLeast(buffer.AsSpan(2, block - 2), block - 2, false);
                if (count <= 2) return 0;
            }
            return 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    // High 16 bits = width, low 16 bits = height. Zero delegates to WIC.
    internal static uint Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > Limit || bytes.Length < 2 || bytes[0] != 255 || bytes[1] != 216) return 0;
        int i = 2;
        while (i + 4 <= bytes.Length)
        {
            if (bytes[i++] != 255) return 0;
            while (i < bytes.Length && bytes[i] == 255) i++;
            if (i + 3 > bytes.Length) return 0;
            var marker = bytes[i++];
            var length = BinaryPrimitives.ReadUInt16BigEndian(bytes[i..]);
            if (length < 2 || length > bytes.Length - i) return 0;
            if (marker is 0xC0 or 0xC1 or 0xC2)
            {
                if (length < 11 || bytes[i + 2] != 8 || length != 8 + 3 * bytes[i + 7]) return 0;
                var h = BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 3)..]);
                var w = BinaryPrimitives.ReadUInt16BigEndian(bytes[(i + 5)..]);
                return w == 0 || h == 0 ? 0 : ((uint)w << 16) | h;
            }
            if (marker is not (>= 0xE0 and <= 0xEF or 0xFE or 0xDB or 0xC4 or 0xDD)) return 0;
            i += length;
        }
        return 0;
    }
}
