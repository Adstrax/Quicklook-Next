// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Threading;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace QuickLook.Plugin.ImageViewer.Helpers;

internal enum ImageContainerInspectionResult
{
    Valid,
    Truncated,
    TypeMismatch,
    Malformed,
}

internal enum IsoBrandMatchResult
{
    NoMatch,
    Match,
    Inconclusive,
}

internal sealed class ImageContainerTruncatedException()
    : Exception("The image file ends before its container is complete.");

internal sealed class ImageFileTypeMismatchException()
    : Exception("The file content does not match its image extension.");

internal sealed class ImageContainerMalformedException()
    : Exception("The image container has an invalid structure.");

internal static class StaticImageIntegrity
{
    private const int JpegBlockSize = 64 * 1024;
    private const int IsoBrandSearchBytes = 64 * 1024;
    private const int MaximumJpegHeaderMarkers = 10000;

    private static readonly byte[] PngSignature =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    private static readonly byte[] JpegSignature = [0xFF, 0xD8, 0xFF];
    private static readonly byte[] BmpSignature = [(byte)'B', (byte)'M'];
    private static readonly byte[] TiffLittleEndianSignature = [(byte)'I', (byte)'I'];
    private static readonly byte[] TiffBigEndianSignature = [(byte)'M', (byte)'M'];
    private static readonly byte[] IsoFtypType = [(byte)'f', (byte)'t', (byte)'y', (byte)'p'];

    // A layout hint only. The normal container check and pixel decode still run.
    internal static bool TryReadPngSize(Stream stream, out int width, out int height)
    {
        width = height = 0;
        Span<byte> header = stackalloc byte[33];
        if (stream.ReadAtLeast(header, header.Length, false) != header.Length ||
            !header.StartsWith(PngSignature) ||
            BinaryPrimitives.ReadUInt32BigEndian(header[8..]) != 13 ||
            !header.Slice(12, 4).SequenceEqual("IHDR"u8))
            return false;

        int w = BinaryPrimitives.ReadInt32BigEndian(header[16..]);
        int h = BinaryPrimitives.ReadInt32BigEndian(header[20..]);
        if (w <= 0 || h <= 0)
            return false;
        width = w;
        height = h;
        return true;
    }

    public static void Validate(string path, CancellationToken token = default)
    {
        if (string.IsNullOrWhiteSpace(path))
            return;

        var file = new FileInfo(path);
        if (file.Length == 0)
            throw new ImageContainerTruncatedException();

        var extension = Path.GetExtension(path);
        if (!IsInspectableExtension(extension))
            return;

        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);

        switch (Inspect(stream, extension, token))
        {
            case ImageContainerInspectionResult.Truncated:
                throw new ImageContainerTruncatedException();
            case ImageContainerInspectionResult.TypeMismatch:
                throw new ImageFileTypeMismatchException();
            case ImageContainerInspectionResult.Malformed:
                throw new ImageContainerMalformedException();
        }
    }

    internal static ImageContainerInspectionResult Inspect(Stream stream, string extension, CancellationToken token = default)
    {
        if (stream == null || !stream.CanRead || !stream.CanSeek)
            return ImageContainerInspectionResult.Valid;

        var originalPosition = stream.Position;
        try
        {
            if (stream.Length == 0)
                return ImageContainerInspectionResult.Truncated;

            return extension?.ToLowerInvariant() switch
            {
                ".png" or ".apng" => InspectPng(stream, token),
                ".jpg" or ".jpeg" or ".jfif" => InspectJpeg(stream, token),
                ".bmp" => InspectBmp(stream),
                ".tif" or ".tiff" => InspectTiff(stream),
                ".avif" or ".heic" or ".heif" => InspectIsoBmff(stream, extension),
                _ => ImageContainerInspectionResult.Valid,
            };
        }
        catch (IOException)
        {
            // A read failure is not evidence that the container is malformed. Let the real
            // decoder provide the useful error and avoid a false failure on a transient device.
            return ImageContainerInspectionResult.Valid;
        }
        catch (ArgumentException)
        {
            return ImageContainerInspectionResult.Valid;
        }
        finally
        {
            try
            {
                stream.Position = originalPosition;
            }
            catch (IOException)
            {
            }
        }
    }

    internal static bool IsObviouslyTruncated(Stream stream, string extension)
        => Inspect(stream, extension) == ImageContainerInspectionResult.Truncated;

    private static bool IsInspectableExtension(string extension)
    {
        return extension?.ToLowerInvariant() is
            ".png" or ".apng" or
            ".jpg" or ".jpeg" or ".jfif" or
            ".bmp" or
            ".tif" or ".tiff" or
            ".avif" or ".heic" or ".heif";
    }

    private static ImageContainerInspectionResult InspectPng(Stream stream, CancellationToken token)
    {
        var signature = CheckSignature(stream, PngSignature);
        if (signature != ImageContainerInspectionResult.Valid)
            return signature;

        var position = (long)PngSignature.Length;
        Span<byte> chunkHeader = stackalloc byte[8];
        while (position + chunkHeader.Length <= stream.Length)
        {
            token.ThrowIfCancellationRequested();
            if (!TryReadAt(stream, position, chunkHeader))
                return ImageContainerInspectionResult.Truncated;

            var dataLength = BinaryPrimitives.ReadUInt32BigEndian(chunkHeader);
            var isEnd = chunkHeader[4..].SequenceEqual("IEND"u8);
            var nextPosition = position + 12L + dataLength;

            if (nextPosition <= position)
                return ImageContainerInspectionResult.Malformed;
            if (nextPosition > stream.Length)
                return ImageContainerInspectionResult.Truncated;
            if (isEnd)
                return ImageContainerInspectionResult.Valid;

            position = nextPosition;
        }

        return ImageContainerInspectionResult.Truncated;
    }

    private static ImageContainerInspectionResult InspectJpeg(Stream stream, CancellationToken token)
    {
        var signature = CheckSignature(stream, JpegSignature);
        if (signature != ImageContainerInspectionResult.Valid)
            return signature;

        // The signature already contains the first 0xFF marker prefix after SOI.
        var position = 2L;
        var markerCount = 0;
        while (position < stream.Length)
        {
            if (!TryReadByteAt(stream, position++, out var prefix))
                return ImageContainerInspectionResult.Truncated;
            if (prefix != 0xFF)
                return ImageContainerInspectionResult.Malformed;

            byte marker;
            do
            {
                if (!TryReadByteAt(stream, position++, out marker))
                    return ImageContainerInspectionResult.Truncated;
            }
            while (marker == 0xFF);

            if (marker == 0xD9)
                return ImageContainerInspectionResult.Valid;
            if (marker == 0x00 || marker == 0xD8)
                return ImageContainerInspectionResult.Malformed;

            if (marker == 0x01 || marker is >= 0xD0 and <= 0xD7)
                continue;

            if (position + 2 > stream.Length)
                return ImageContainerInspectionResult.Truncated;
            if (!TryReadUInt16BigEndianAt(stream, position, out var segmentLength))
                return ImageContainerInspectionResult.Truncated;
            if (segmentLength < 2)
                return ImageContainerInspectionResult.Malformed;

            var segmentEnd = position + segmentLength;
            if (segmentEnd > stream.Length)
                return ImageContainerInspectionResult.Truncated;

            if (marker == 0xDA)
            {
                return HasJpegEndMarker(stream, segmentEnd, token)
                    ? ImageContainerInspectionResult.Valid
                    : ImageContainerInspectionResult.Truncated;
            }

            position = segmentEnd;
            if (++markerCount > MaximumJpegHeaderMarkers)
                return ImageContainerInspectionResult.Valid;
        }

        return ImageContainerInspectionResult.Truncated;
    }

    private static ImageContainerInspectionResult InspectBmp(Stream stream)
    {
        var signature = CheckSignature(stream, BmpSignature);
        if (signature != ImageContainerInspectionResult.Valid)
            return signature;

        const int minimumHeaderLength = 18;
        if (stream.Length < minimumHeaderLength)
            return ImageContainerInspectionResult.Truncated;

        Span<byte> header = stackalloc byte[minimumHeaderLength];
        if (!TryReadAt(stream, 0, header))
            return ImageContainerInspectionResult.Truncated;

        var declaredFileSize = BinaryPrimitives.ReadUInt32LittleEndian(header[2..6]);
        var pixelDataOffset = BinaryPrimitives.ReadUInt32LittleEndian(header[10..14]);
        var dibHeaderSize = BinaryPrimitives.ReadUInt32LittleEndian(header[14..18]);
        var actualFileSize = stream.Length;

        if (declaredFileSize != 0 && declaredFileSize > actualFileSize)
            return ImageContainerInspectionResult.Truncated;
        if (pixelDataOffset > actualFileSize)
            return ImageContainerInspectionResult.Truncated;
        if (dibHeaderSize < 12)
            return ImageContainerInspectionResult.Malformed;
        if (14L + dibHeaderSize > actualFileSize)
            return ImageContainerInspectionResult.Truncated;
        if (pixelDataOffset < 14L + dibHeaderSize)
            return ImageContainerInspectionResult.Malformed;

        return ImageContainerInspectionResult.Valid;
    }

    private static ImageContainerInspectionResult InspectTiff(Stream stream)
    {
        var littleEndianSignature = CheckSignature(stream, TiffLittleEndianSignature);
        var bigEndianSignature = CheckSignature(stream, TiffBigEndianSignature);
        if (littleEndianSignature != ImageContainerInspectionResult.Valid &&
            bigEndianSignature != ImageContainerInspectionResult.Valid)
        {
            return littleEndianSignature == ImageContainerInspectionResult.Truncated ||
                   bigEndianSignature == ImageContainerInspectionResult.Truncated
                ? ImageContainerInspectionResult.Truncated
                : ImageContainerInspectionResult.TypeMismatch;
        }

        var littleEndian = littleEndianSignature == ImageContainerInspectionResult.Valid;
        if (stream.Length < 8)
            return ImageContainerInspectionResult.Truncated;
        if (!TryReadUInt16At(stream, 2, littleEndian, out var magic))
            return ImageContainerInspectionResult.Truncated;

        return magic switch
        {
            42 => InspectClassicTiff(stream, littleEndian),
            43 => InspectBigTiff(stream, littleEndian),
            _ => ImageContainerInspectionResult.Malformed,
        };
    }

    private static ImageContainerInspectionResult InspectClassicTiff(Stream stream, bool littleEndian)
    {
        if (!TryReadUInt32At(stream, 4, littleEndian, out var ifdOffset))
            return ImageContainerInspectionResult.Truncated;
        if (ifdOffset < 8)
            return ImageContainerInspectionResult.Malformed;
        if (ifdOffset + 2L > stream.Length)
            return ImageContainerInspectionResult.Truncated;
        if (!TryReadUInt16At(stream, ifdOffset, littleEndian, out var entryCount))
            return ImageContainerInspectionResult.Truncated;

        var available = stream.Length - ifdOffset;
        if (available < 6)
            return ImageContainerInspectionResult.Truncated;

        var required = 2L + entryCount * 12L + 4L;
        return required > available
            ? ImageContainerInspectionResult.Truncated
            : ImageContainerInspectionResult.Valid;
    }

    private static ImageContainerInspectionResult InspectBigTiff(Stream stream, bool littleEndian)
    {
        if (!TryReadUInt16At(stream, 4, littleEndian, out var offsetSize) ||
            !TryReadUInt16At(stream, 6, littleEndian, out var reserved))
        {
            return ImageContainerInspectionResult.Truncated;
        }
        if (stream.Length < 16)
            return ImageContainerInspectionResult.Truncated;
        if (offsetSize != 8 || reserved != 0)
            return ImageContainerInspectionResult.Malformed;
        if (!TryReadUInt64At(stream, 8, littleEndian, out var ifdOffset))
            return ImageContainerInspectionResult.Truncated;
        if (ifdOffset < 16)
            return ImageContainerInspectionResult.Malformed;
        if (ifdOffset > (ulong)stream.Length - 8)
            return ImageContainerInspectionResult.Truncated;
        if (!TryReadUInt64At(stream, (long)ifdOffset, littleEndian, out var entryCount))
            return ImageContainerInspectionResult.Truncated;
        var available = (ulong)stream.Length - ifdOffset;
        return available < 16 || entryCount > (available - 16) / 20
            ? ImageContainerInspectionResult.Truncated
            : ImageContainerInspectionResult.Valid;
    }

    private static ImageContainerInspectionResult InspectIsoBmff(Stream stream, string extension)
    {
        var ftypPrefix = CheckIsoFtypPrefix(stream);
        if (ftypPrefix != ImageContainerInspectionResult.Valid)
            return ftypPrefix;

        var position = 0L;
        var boxCount = 0;
        var foundExpectedBrand = false;
        Span<byte> header = stackalloc byte[16];
        while (position < stream.Length)
        {
            if (stream.Length - position < 8)
                return ImageContainerInspectionResult.Truncated;

            if (!TryReadAt(stream, position, header[..8]))
                return ImageContainerInspectionResult.Truncated;

            var size32 = BinaryPrimitives.ReadUInt32BigEndian(header);
            var boxType = Encoding.ASCII.GetString(header[4..8]);
            long boxSize;
            if (size32 == 1)
            {
                if (stream.Length - position < 16 ||
                    !TryReadAt(stream, position + 8, header[8..16]))
                {
                    return ImageContainerInspectionResult.Truncated;
                }

                var size64 = BinaryPrimitives.ReadUInt64BigEndian(header[8..16]);
                if (size64 < 16)
                    return ImageContainerInspectionResult.Malformed;
                if (size64 > (ulong)(stream.Length - position))
                    return ImageContainerInspectionResult.Truncated;
                boxSize = (long)size64;
            }
            else if (size32 == 0)
            {
                boxSize = stream.Length - position;
            }
            else
            {
                if (size32 < 8)
                    return ImageContainerInspectionResult.Malformed;
                boxSize = size32;
            }

            if (boxSize > stream.Length - position)
                return ImageContainerInspectionResult.Truncated;
            if (boxCount == 0 && boxType != "ftyp")
                return ImageContainerInspectionResult.TypeMismatch;
            if (boxType == "ftyp")
            {
                var brandMatch = IsoBrandMatchesExtension(stream, position, boxSize, extension);
                if (brandMatch != IsoBrandMatchResult.NoMatch)
                    foundExpectedBrand = true;
            }

            position += boxSize;
            boxCount++;
        }

        return foundExpectedBrand
            ? ImageContainerInspectionResult.Valid
            : ImageContainerInspectionResult.TypeMismatch;
    }

    private static ImageContainerInspectionResult CheckIsoFtypPrefix(Stream stream)
    {
        if (stream.Length < 8)
            return ImageContainerInspectionResult.Truncated;

        Span<byte> header = stackalloc byte[8];
        if (!TryReadAt(stream, 0, header))
            return ImageContainerInspectionResult.Truncated;
        return header[4..].SequenceEqual(IsoFtypType)
            ? ImageContainerInspectionResult.Valid
            : ImageContainerInspectionResult.TypeMismatch;
    }

    private static IsoBrandMatchResult IsoBrandMatchesExtension(
        Stream stream,
        long boxPosition,
        long boxSize,
        string extension)
    {
        if (boxSize < 16)
            return IsoBrandMatchResult.NoMatch;

        var availableBrandBytes = boxSize - 16;
        var bytesToRead = (int)Math.Min(availableBrandBytes, IsoBrandSearchBytes);
        var brandBytes = new byte[bytesToRead];
        if (!TryReadAt(stream, boxPosition + 16, brandBytes))
            return IsoBrandMatchResult.NoMatch;

        foreach (var brand in EnumerateBrands(brandBytes))
        {
            if (extension.Equals(".avif", StringComparison.OrdinalIgnoreCase) &&
                (brand == "avif" || brand == "avis"))
            {
                return IsoBrandMatchResult.Match;
            }

            if (extension.Equals(".heic", StringComparison.OrdinalIgnoreCase) &&
                (brand == "heic" || brand == "heix" || brand == "hevc" ||
                 brand == "hevx" || brand == "heim" || brand == "heis" ||
                 brand == "hevm" || brand == "hevs"))
            {
                return IsoBrandMatchResult.Match;
            }

            if (extension.Equals(".heif", StringComparison.OrdinalIgnoreCase) &&
                (brand == "mif1" || brand == "msf1" || brand == "avif" ||
                 brand == "avis" || brand == "heic" || brand == "heix" ||
                 brand == "hevc" || brand == "hevx" || brand == "heim" ||
                 brand == "heis" || brand == "hevm" || brand == "hevs"))
            {
                return IsoBrandMatchResult.Match;
            }
        }

        // An unusually large ftyp box may store the matching compatible brand beyond the
        // bounded search. Defer that rare case to the real decoder instead of falsely
        // declaring the extension wrong.
        return availableBrandBytes > bytesToRead
            ? IsoBrandMatchResult.Inconclusive
            : IsoBrandMatchResult.NoMatch;
    }

    private static IEnumerable<string> EnumerateBrands(byte[] data)
    {
        for (var offset = 0; offset + 4 <= data.Length; offset += 4)
            yield return Encoding.ASCII.GetString(data, offset, 4);
    }

    private static bool HasJpegEndMarker(Stream stream, long scanStart, CancellationToken token)
    {
        // A phone can append depth data or a video after the main JPEG. Never
        // count an EXIF thumbnail before the first scan as the main image.
        var end = stream.Length;
        Span<byte> last = stackalloc byte[2];
        if (end - scanStart < 2)
            return false;
        if (TryReadAt(stream, end - 2, last) && last[0] == 0xFF && last[1] == 0xD9)
            return true;

        var buffer = ArrayPool<byte>.Shared.Rent(JpegBlockSize);
        try
        {
            while (end - scanStart >= 2)
            {
                token.ThrowIfCancellationRequested();
                var start = Math.Max(scanStart, end - JpegBlockSize);
                var block = buffer.AsSpan(0, (int)(end - start));
                if (!TryReadAt(stream, start, block))
                    return false;
                if (block.IndexOf((ReadOnlySpan<byte>)[0xFF, 0xD9]) >= 0)
                    return true;
                // Overlap by one byte for markers split between reads.
                end = start + 1;
            }
            return false;
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static ImageContainerInspectionResult CheckSignature(
        Stream stream,
        ReadOnlySpan<byte> signature)
    {
        var prefixLength = (int)Math.Min(stream.Length, signature.Length);
        Span<byte> prefix = stackalloc byte[signature.Length];
        if (!TryReadAt(stream, 0, prefix[..prefixLength]))
            return ImageContainerInspectionResult.Truncated;
        if (!prefix[..prefixLength].SequenceEqual(signature[..prefixLength]))
            return ImageContainerInspectionResult.TypeMismatch;

        return stream.Length < signature.Length
            ? ImageContainerInspectionResult.Truncated
            : ImageContainerInspectionResult.Valid;
    }

    private static bool TryReadByteAt(Stream stream, long position, out byte value)
    {
        Span<byte> buffer = stackalloc byte[1];
        if (!TryReadAt(stream, position, buffer))
        {
            value = 0;
            return false;
        }

        value = buffer[0];
        return true;
    }

    private static bool TryReadUInt16At(
        Stream stream,
        long position,
        bool littleEndian,
        out ushort value)
    {
        Span<byte> buffer = stackalloc byte[2];
        if (!TryReadAt(stream, position, buffer))
        {
            value = 0;
            return false;
        }

        value = littleEndian
            ? BinaryPrimitives.ReadUInt16LittleEndian(buffer)
            : BinaryPrimitives.ReadUInt16BigEndian(buffer);
        return true;
    }

    private static bool TryReadUInt16BigEndianAt(
        Stream stream,
        long position,
        out ushort value)
    {
        Span<byte> buffer = stackalloc byte[2];
        if (!TryReadAt(stream, position, buffer))
        {
            value = 0;
            return false;
        }

        value = BinaryPrimitives.ReadUInt16BigEndian(buffer);
        return true;
    }

    private static bool TryReadUInt32At(
        Stream stream,
        long position,
        bool littleEndian,
        out uint value)
    {
        Span<byte> buffer = stackalloc byte[4];
        if (!TryReadAt(stream, position, buffer))
        {
            value = 0;
            return false;
        }

        value = littleEndian
            ? BinaryPrimitives.ReadUInt32LittleEndian(buffer)
            : BinaryPrimitives.ReadUInt32BigEndian(buffer);
        return true;
    }

    private static bool TryReadUInt64At(
        Stream stream,
        long position,
        bool littleEndian,
        out ulong value)
    {
        Span<byte> buffer = stackalloc byte[8];
        if (!TryReadAt(stream, position, buffer))
        {
            value = 0;
            return false;
        }

        value = littleEndian
            ? BinaryPrimitives.ReadUInt64LittleEndian(buffer)
            : BinaryPrimitives.ReadUInt64BigEndian(buffer);
        return true;
    }

    private static bool TryReadAt(Stream stream, long position, Span<byte> buffer)
    {
        if (position < 0 || position > stream.Length - buffer.Length)
            return false;

        stream.Position = position;
        var totalRead = 0;
        while (totalRead < buffer.Length)
        {
            var read = stream.Read(buffer[totalRead..]);
            if (read == 0)
                return false;

            totalRead += read;
        }

        return true;
    }
}
