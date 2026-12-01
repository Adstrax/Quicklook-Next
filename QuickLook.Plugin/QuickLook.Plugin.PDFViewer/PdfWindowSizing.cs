// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.Windows;

namespace QuickLook.Plugin.PDFViewer;

/// <summary>
/// Chooses a PDF preview size from the page shape while treating the thumbnail rail and the page
/// as fixed UI that must not be scaled together with the page. Scaling page + rail made the fixed
/// rail take a larger share of a smaller window, leaving portrait pages fitted by width with unused
/// space above and below. The page itself reaches the reading-area edges; whitespace supplied by the
/// PDF document remains part of the page and is never cropped.
/// </summary>
internal static class PdfWindowSizing
{
    internal const double ThumbnailRailWidth = 180d;

    internal static Size FitPageAndRail(Size pageSize, Size desktop, double maxRatio, bool showRail)
    {
        if (!IsUsable(pageSize.Width) || !IsUsable(pageSize.Height))
            return new Size();

        var ratio = IsUsable(maxRatio) && maxRatio <= 1d ? maxRatio : 1d;
        if (ratio <= 0d)
            ratio = 1d;

        if (!IsUsable(desktop.Width) || !IsUsable(desktop.Height))
            return pageSize;

        var rail = showRail ? ThumbnailRailWidth : 0d;
        var pageAreaWidth = Math.Max(1d, desktop.Width * ratio - rail);
        var pageAreaHeight = Math.Max(1d, desktop.Height * ratio);
        var scale = Math.Min(pageAreaWidth / pageSize.Width, pageAreaHeight / pageSize.Height);

        if (!IsUsable(scale) || scale <= 0d)
            return pageSize;

        return new Size(
            pageSize.Width * scale + rail,
            pageSize.Height * scale);
    }

    private static bool IsUsable(double value) =>
        value > 0d && !double.IsNaN(value) && !double.IsInfinity(value);
}
