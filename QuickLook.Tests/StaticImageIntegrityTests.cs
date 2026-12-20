// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLook.Plugin.ImageViewer.Helpers;
using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace QuickLook.Tests;

internal sealed class StaticImageIntegrityTests
{
    private static readonly byte[] PngSignature =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public void CompletePngIsAccepted()
    {
        using var stream = CreatePng(
            Chunk("IHDR", new byte[13]),
            Chunk("IDAT", [1, 2, 3]),
            Chunk("IEND", []));

        Assert.False(
            StaticImageIntegrity.IsObviouslyTruncated(stream, ".png"),
            "a PNG with a complete IEND chunk is valid");
    }

    public void CancelledPngScanRestoresPosition()
    {
        using var stream = CreatePng(Chunk("IHDR", new byte[13]), Chunk("IEND", []));
        stream.Position = 3;
        try
        {
            StaticImageIntegrity.Inspect(stream, ".png", new System.Threading.CancellationToken(true));
        }
        catch (OperationCanceledException)
        {
            Assert.True(stream.Position == 3, "original position restored");
            return;
        }
        throw new Exception("PNG scan ignored cancellation");
    }

    public void PngWithoutEndChunkIsRejected()
    {
        using var stream = CreatePng(
            Chunk("IHDR", new byte[13]),
            Chunk("IDAT", [1, 2, 3]));

        Assert.True(
            StaticImageIntegrity.IsObviouslyTruncated(stream, ".png"),
            "a PNG that ends before IEND is incomplete");
    }

    public void PngChunkBeyondEndOfFileIsRejected()
    {
        using var stream = new MemoryStream([
            .. PngSignature,
            0, 0, 0, 40,
            (byte)'I', (byte)'D', (byte)'A', (byte)'T',
            1, 2, 3,
        ]);

        Assert.True(
            StaticImageIntegrity.IsObviouslyTruncated(stream, ".png"),
            "a chunk length may not extend beyond the file");
    }

    public void HeaderDimensionsSupportProgressiveAndSkipEmbeddedFrames()
    {
        foreach (byte marker in new byte[] { 0xC0, 0xC1, 0xC2 })
        {
            byte[] bytes = [255, 216, 255, 225, 0, 6, 255, 192, 255, 217,
                255, 255, marker, 0, 11, 8, 1, 2, 3, 4, 1, 1, 17, 0];
            Assert.Equal(0x03040102u, JpegDimensions.Parse(bytes), "stored width and height");
            for (int i = 0; i < bytes.Length; i++)
                Assert.Equal(0u, JpegDimensions.Parse(bytes.AsSpan(0, i)), "partial frame falls back");
        }
    }

    public void PhoneHeaderBeyondMultipleMetadataBlocks()
    {
        var path = Path.Combine(Path.GetTempPath(), $"测试 {Guid.NewGuid():N}.JPG");
        try
        {
            using (var file = File.Create(path))
            {
                file.Write([255, 216]);
                for (int i = 0; i < 5; i++)
                    file.Write(JpegSegment(0xE6, 65404));
                file.Write([255, 192, 0, 11, 8, 0x11, 0x10, 7, 0x40, 1, 1, 17, 0]);
            }
            if (Environment.GetEnvironmentVariable("QL_JPEG_SIZE") != "wic")
                Assert.Equal((1856u << 16) | 4368u, JpegDimensions.Read(path), "large APP payloads skipped");
            Assert.True(StaticImageIntegrity.IsObviouslyTruncated(new MemoryStream(File.ReadAllBytes(path)), ".jpg"),
                "dimension hint does not replace integrity validation");
        }
        finally { File.Delete(path); }
    }

    public void UnknownOrMalformedJpegDimensionsDeferToDecoder()
    {
        Assert.Equal(0u, JpegDimensions.Parse([255, 216, 255, 225, 0, 1]), "bad segment length");
        Assert.Equal(0u, JpegDimensions.Parse([255, 216, 255, 218, 0, 2]), "scan before frame");
        Assert.Equal(0u, JpegDimensions.Parse([255, 216, 255, 192, 0, 11, 8, 0, 0, 3, 4, 1, 1, 17, 0]), "zero height");
        Assert.Equal(0u, JpegDimensions.Parse([255, 216, 255, 192, 0, 11, 8, 1, 2, 3, 4, 3, 1, 17, 0]), "component mismatch");
    }

    public void CompleteJpegIsAccepted()
    {
        using var stream = new MemoryStream([
            0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 0, 0,
            0xFF, 0xD9,
        ]);

        Assert.False(
            StaticImageIntegrity.IsObviouslyTruncated(stream, ".jpg"),
            "a JPEG with an end-of-image marker is complete");
    }

    public void JpegWithTruncatedExifSegmentIsRejected()
    {
        using var stream = new MemoryStream([
            0xFF, 0xD8, 0xFF, 0xE1, 0, 32,
            (byte)'E', (byte)'x', (byte)'i', (byte)'f',
        ]);

        Assert.Equal(
            ImageContainerInspectionResult.Truncated,
            StaticImageIntegrity.Inspect(stream, ".jpg"),
            "an APP1 segment may not extend beyond the file");
    }

    public void ProgressiveJpegWithCompleteHeaderIsAccepted()
    {
        using var stream = new MemoryStream([
            0xFF, 0xD8,
            .. JpegSegment(0xE1, 8),
            .. JpegSegment(0xC2, 8),
            .. JpegSegment(0xC4, 4),
            .. JpegSegment(0xDA, 6),
            1, 2, 3,
            0xFF, 0xD9,
        ]);

        Assert.Equal(
            ImageContainerInspectionResult.Valid,
            StaticImageIntegrity.Inspect(stream, ".jpeg"),
            "progressive scan markers and bounded header segments are valid");
    }

    public void JpegWithPhoneTrailerOrSplitMarkerIsAccepted()
    {
        foreach (var length in new[] { 65535, 116463, 3 * 65536 + 1 })
        {
            using var stream = new MemoryStream();
            stream.Write([0xFF, 0xD8]);
            stream.Write(JpegSegment(0xDA, 6));
            stream.Write([0x12, 0x34, 0xFF, 0xD9]);
            stream.Write(new byte[length]);
            stream.Position = 3;
            Assert.Equal(ImageContainerInspectionResult.Valid,
                StaticImageIntegrity.Inspect(stream, ".JPG"), "metadata after main JPEG is allowed");
            Assert.Equal(3L, stream.Position, "inspection preserves stream position");
        }
    }

    public void ExifThumbnailCannotHideATruncatedMainJpeg()
    {
        using var stream = new MemoryStream([
            0xFF, 0xD8, 0xFF, 0xE1, 0, 6, 0xFF, 0xD8, 0xFF, 0xD9,
            .. JpegSegment(0xDA, 6), 0x12, 0x34, 0x56
        ]);
        Assert.True(StaticImageIntegrity.IsObviouslyTruncated(stream, ".jpg"),
            "the thumbnail end marker is before the main scan");
    }

    public void JpegWithoutEndMarkerIsRejected()
    {
        using var stream = new MemoryStream([
            0xFF, 0xD8,
            .. JpegSegment(0xDA, 4),
            0x12, 0x34, 0x56,
        ]);

        Assert.True(
            StaticImageIntegrity.IsObviouslyTruncated(stream, ".jpeg"),
            "a JPEG that ends inside image data is incomplete");
    }

    public void CompleteBmpIsAccepted()
    {
        using var stream = CreateBmp(
            declaredFileSize: 54,
            pixelDataOffset: 54,
            actualFileSize: 54);

        Assert.False(
            StaticImageIntegrity.IsObviouslyTruncated(stream, ".bmp"),
            "a BMP whose declared size matches the file is valid");
    }

    public void BmpShorterThanItsHeaderIsRejected()
    {
        using var stream = CreateBmp(
            declaredFileSize: 200,
            pixelDataOffset: 54,
            actualFileSize: 80);

        Assert.True(
            StaticImageIntegrity.IsObviouslyTruncated(stream, ".bmp"),
            "a BMP shorter than its declared file size is incomplete");
    }

    public void CompleteClassicTiffIsAccepted()
    {
        using var stream = CreateClassicTiff(entryCount: 0, includeEntries: false);

        Assert.Equal(
            ImageContainerInspectionResult.Valid,
            StaticImageIntegrity.Inspect(stream, ".tif"),
            "a TIFF whose first IFD fits in the file is structurally valid");
    }

    public void TiffWithMissingIfdEntriesIsRejected()
    {
        using var stream = CreateClassicTiff(entryCount: 1, includeEntries: false);

        Assert.Equal(
            ImageContainerInspectionResult.Truncated,
            StaticImageIntegrity.Inspect(stream, ".tiff"),
            "a TIFF that ends before its IFD entries is incomplete");
    }

    public void CompleteBigTiffIsAccepted()
    {
        using var stream = CreateBigTiff(entryCount: 0, includeEntries: false);

        Assert.Equal(
            ImageContainerInspectionResult.Valid,
            StaticImageIntegrity.Inspect(stream, ".tiff"),
            "BigTIFF uses its 64-bit IFD layout without being rejected");
    }

    public void CompleteAvifIsAccepted()
    {
        using var stream = CreateAvifBoxes("avif");

        Assert.Equal(
            ImageContainerInspectionResult.Valid,
            StaticImageIntegrity.Inspect(stream, ".avif"),
            "a complete ISO-BMFF file with an AVIF brand is valid");
    }

    public void TruncatedAvifBoxIsRejected()
    {
        var data = CreateAvifBoxes("avif").ToArray();
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(0, 4), 100);
        using var stream = new MemoryStream(data);

        Assert.Equal(
            ImageContainerInspectionResult.Truncated,
            StaticImageIntegrity.Inspect(stream, ".avif"),
            "an ISO-BMFF box may not extend beyond the file");
    }

    public void AvifExtensionRequiresAnAvifBrand()
    {
        using var stream = CreateAvifBoxes("heic");

        Assert.Equal(
            ImageContainerInspectionResult.TypeMismatch,
            StaticImageIntegrity.Inspect(stream, ".avif"),
            "a HEIC-branded container is not an AVIF file");
    }

    public void ZeroByteImageIsReportedAsTruncated()
    {
        using var stream = new MemoryStream([]);

        Assert.Equal(
            ImageContainerInspectionResult.Truncated,
            StaticImageIntegrity.Inspect(stream, ".png"),
            "an empty image file has no complete container");
    }

    public void PngContentWithJpegExtensionIsTypeMismatch()
    {
        using var stream = CreatePng(Chunk("IEND", []));

        Assert.Equal(
            ImageContainerInspectionResult.TypeMismatch,
            StaticImageIntegrity.Inspect(stream, ".jpg"),
            "a confidently different signature is reported as a type mismatch");
    }

    public void UnsupportedExtensionsAreNotInspected()
    {
        using var stream = new MemoryStream([1, 2, 3]);

        Assert.False(
            StaticImageIntegrity.IsObviouslyTruncated(stream, ".gif"),
            "formats with their own animation parsers are left untouched");
    }

    public void InspectionRestoresTheCallersStreamPosition()
    {
        using var stream = CreatePng(
            Chunk("IHDR", new byte[13]),
            Chunk("IEND", []));
        stream.Position = 5;

        _ = StaticImageIntegrity.IsObviouslyTruncated(stream, ".png");

        Assert.Equal(5L, stream.Position, "container probing must not consume the stream");
    }

    private static MemoryStream CreatePng(params byte[][] chunks)
    {
        var stream = new MemoryStream();
        stream.Write(PngSignature);
        foreach (var chunk in chunks)
            stream.Write(chunk);
        stream.Position = 0;
        return stream;
    }

    private static byte[] Chunk(string name, byte[] data)
    {
        using var stream = new MemoryStream();
        stream.Write([
            (byte)(data.Length >> 24),
            (byte)(data.Length >> 16),
            (byte)(data.Length >> 8),
            (byte)data.Length,
        ]);
        stream.Write(Encoding.ASCII.GetBytes(name));
        stream.Write(data);
        stream.Write(new byte[4]);
        return stream.ToArray();
    }

    private static MemoryStream CreateBmp(
        uint declaredFileSize,
        uint pixelDataOffset,
        int actualFileSize)
    {
        var data = new byte[Math.Max(actualFileSize, 18)];
        data[0] = (byte)'B';
        data[1] = (byte)'M';
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(2, 4), declaredFileSize);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(10, 4), pixelDataOffset);
        return new MemoryStream(data, 0, actualFileSize, writable: false);
    }

    private static byte[] JpegSegment(byte marker, int payloadLength)
    {
        var length = payloadLength + 2;
        var data = new byte[payloadLength + 4];
        data[0] = 0xFF;
        data[1] = marker;
        data[2] = (byte)(length >> 8);
        data[3] = (byte)length;
        return data;
    }

    private static MemoryStream CreateClassicTiff(int entryCount, bool includeEntries)
    {
        var requiredEntriesLength = includeEntries ? entryCount * 12 : 0;
        var data = new byte[8 + 2 + requiredEntriesLength + 4];
        data[0] = (byte)'I';
        data[1] = (byte)'I';
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2, 2), 42);
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4, 4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8, 2), (ushort)entryCount);
        return new MemoryStream(data, writable: false);
    }

    private static MemoryStream CreateBigTiff(int entryCount, bool includeEntries)
    {
        var requiredEntriesLength = includeEntries ? entryCount * 20 : 0;
        var data = new byte[16 + 8 + requiredEntriesLength + 8];
        data[0] = (byte)'I';
        data[1] = (byte)'I';
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(2, 2), 43);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(4, 2), 8);
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(8, 8), 16);
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(16, 8), (ulong)entryCount);
        return new MemoryStream(data, writable: false);
    }

    private static MemoryStream CreateAvifBoxes(string brand)
    {
        var brands = new byte[12];
        Encoding.ASCII.GetBytes(brand).CopyTo(brands, 0);
        Encoding.ASCII.GetBytes(brand).CopyTo(brands, 8);
        var stream = new MemoryStream();
        stream.Write(CreateIsoBox("ftyp", brands));
        stream.Write(CreateIsoBox("mdat", []));
        stream.Position = 0;
        return stream;
    }

    private static byte[] CreateIsoBox(string type, byte[] payload)
    {
        var data = new byte[payload.Length + 8];
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(0, 4), (uint)data.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(data, 4);
        payload.CopyTo(data, 8);
        return data;
    }

    public void PngLayoutReadsOnlyTheHeader()
    {
        var data = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(data, 72000);
        BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(4), 1200);
        using var stream = CreatePng(Chunk("IHDR", data), Chunk("IDAT", new byte[100]));
        Assert.True(StaticImageIntegrity.TryReadPngSize(stream, out var w, out var h), "PNG dimensions");
        Assert.Equal(72000, w, "full width");
        Assert.Equal(1200, h, "height");
        Assert.Equal(33L, stream.Position, "pixel data untouched");
    }

    public void InvalidPngHeaderFallsBackToDecoder()
    {
        using var truncated = CreatePng(Chunk("IHDR", new byte[12]));
        using var empty = CreatePng(Chunk("IHDR", new byte[13]));
        using var wrong = CreatePng(Chunk("IDAT", new byte[13]));
        foreach (var stream in new[] { truncated, empty, wrong })
            Assert.False(StaticImageIntegrity.TryReadPngSize(stream, out _, out _), "invalid layout hint");
    }
}
