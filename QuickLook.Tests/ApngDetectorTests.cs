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

using QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;
using System;
using System.IO;
using System.Text;

namespace QuickLook.Tests;

internal sealed class ApngDetectorTests
{
    private static readonly byte[] PngSignature =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public void AnimationControlBeforeIdatIsAnimated()
    {
        using var stream = CreatePng(
            Chunk("IHDR", new byte[13]),
            Chunk("acTL", new byte[8]),
            Chunk("IDAT", [1, 2, 3]));

        Assert.True(ApngDetector.IsAnimated(stream), "acTL before IDAT identifies an APNG");
    }

    public void ImageDataBeforeAnimationControlIsStatic()
    {
        using var stream = CreatePng(
            Chunk("IHDR", new byte[13]),
            Chunk("IDAT", [1, 2, 3]),
            Chunk("acTL", new byte[8]));

        Assert.False(ApngDetector.IsAnimated(stream), "acTL after IDAT is not a valid APNG");
    }

    public void TruncatedChunksAreRejectedWithoutThrowing()
    {
        using var stream = new MemoryStream([
            .. PngSignature,
            0, 0, 0, 13,
            (byte)'I', (byte)'H', (byte)'D', (byte)'R',
            1, 2, 3,
        ]);

        Assert.False(ApngDetector.IsAnimated(stream), "a truncated PNG chunk is not animated");
    }

    public void DetectionRestoresTheCallersStreamPosition()
    {
        using var stream = CreatePng(
            Chunk("IHDR", new byte[13]),
            Chunk("acTL", new byte[8]),
            Chunk("IDAT", [1, 2, 3]));
        stream.Position = 5;

        _ = ApngDetector.IsAnimated(stream);

        Assert.Equal(5L, stream.Position, "APNG probing must not consume the stream");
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
}
