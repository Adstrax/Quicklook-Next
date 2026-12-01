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
using System.Linq;

namespace QuickLook.Tests;

internal sealed class GifTimingTests
{
    public void MissingFrameDelaysUseAUsableDefault()
    {
        var delays = GifTiming.GetFrameDelays(null, 3);

        Assert.Equal(3, delays.Length, "every GIF frame gets a delay");
        Assert.True(
            delays.All(delay => delay == GifTiming.DefaultFrameDelayMilliseconds),
            "missing delay metadata uses the default frame duration");
    }

    public void ShortAndInvalidFrameDelaysAreNormalized()
    {
        var data = new byte[12];
        BitConverter.GetBytes(0).CopyTo(data, 0);
        BitConverter.GetBytes(10).CopyTo(data, 4);
        BitConverter.GetBytes(10_000).CopyTo(data, 8);

        var delays = GifTiming.GetFrameDelays(data, 4);

        Assert.Equal(GifTiming.DefaultFrameDelayMilliseconds, delays[0], "zero uses the default");
        Assert.Equal(100, delays[1], "a normal delay remains unchanged");
        Assert.Equal(GifTiming.MaximumFrameDelayMilliseconds, delays[2], "extreme delays are capped");
        Assert.Equal(GifTiming.DefaultFrameDelayMilliseconds, delays[3],
            "missing trailing metadata uses the default");
    }

    public void MissingLoopMetadataMeansAnInfiniteGif()
    {
        Assert.Equal(0, GifTiming.GetLoopCount(null), "missing loop metadata is infinite");
        Assert.Equal(0, GifTiming.GetLoopCount([1]), "a short loop value is ignored");
    }

    public void FiniteLoopMetadataIsPreserved()
    {
        var data = new byte[2];
        BitConverter.GetBytes((ushort)3).CopyTo(data, 0);

        Assert.Equal(3, GifTiming.GetLoopCount(data), "a finite loop count is preserved");
    }
}
