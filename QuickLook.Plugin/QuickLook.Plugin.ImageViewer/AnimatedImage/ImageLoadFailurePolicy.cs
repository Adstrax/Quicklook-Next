// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

namespace QuickLook.Plugin.ImageViewer.AnimatedImage;

internal static class ImageLoadFailurePolicy
{
    public static bool ShouldReportInitialFailure(
        bool hasVisibleImage,
        bool hasAnimator,
        bool canceled,
        bool faulted,
        bool hasResult)
    {
        if (hasVisibleImage || hasAnimator || canceled)
            return false;

        return faulted || !hasResult;
    }
}
