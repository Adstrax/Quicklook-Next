// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;

namespace QuickLook.Tests;

internal sealed class WebPFrameTimingTests
{
    public void MissingDelayUsesAUsableDefault()
    {
        Assert.Equal(
            WebPFrameTiming.DefaultFrameDelayMilliseconds,
            WebPFrameTiming.NormalizeDelayMilliseconds(0),
            "zero delay uses the safe default");
    }

    public void NormalDelayIsConvertedFromCentiseconds()
    {
        Assert.Equal(
            120,
            WebPFrameTiming.NormalizeDelayMilliseconds(12),
            "WebP stores the frame delay in centiseconds");
    }

    public void ExtremeDelayIsBounded()
    {
        Assert.Equal(
            WebPFrameTiming.MaximumFrameDelayMilliseconds,
            WebPFrameTiming.NormalizeDelayMilliseconds(uint.MaxValue),
            "an extreme delay cannot overflow the animation clock");
    }
}
