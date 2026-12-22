// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;

namespace QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;

internal static class WebPFrameTiming
{
    internal const int DefaultFrameDelayMilliseconds = 100;
    internal const int MinimumFrameDelayMilliseconds = 20;
    internal const int MaximumFrameDelayMilliseconds = 60_000;

    public static int NormalizeDelayMilliseconds(uint animationDelayCentiseconds)
    {
        var milliseconds = animationDelayCentiseconds == 0
            ? DefaultFrameDelayMilliseconds
            : animationDelayCentiseconds * 10L;

        return (int)Math.Clamp(
            milliseconds,
            MinimumFrameDelayMilliseconds,
            MaximumFrameDelayMilliseconds);
    }
}
