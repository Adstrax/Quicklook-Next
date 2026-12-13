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

namespace QuickLook.Common.Helpers;

/// <summary>
/// Chooses a PDF preview size from the page shape while treating the thumbnail rail and the page
/// as fixed UI that must not be scaled together with the page. Scaling page + rail made the fixed
/// rail take a larger share of a smaller window, leaving portrait pages fitted by width with unused
/// space above and below. The page itself reaches the reading-area edges; whitespace supplied by the
/// PDF document remains part of the page and is never cropped.
/// </summary>
public static class DocumentWindowSizing
{
    public const double RailWidth = 180d;
    public const int WordRailWidth = 256;
    public const double DesktopFraction = 0.9d;

    // Preserve the PDF reference height and the A4 reading area. The Word
    // outline is additional space, independent of the document aspect ratio.
    public static Size FitWord(Size pageSize, Size desktop)
    {
        var reference = FitPageAndRail(pageSize, desktop, DesktopFraction, showRail: true);
        if (!IsUsable(reference.Height))
            return new Size();
        var width = reference.Height * (210d / 297d) + WordRailWidth;
        return new Size(IsUsable(desktop.Width) ? Math.Min(width, desktop.Width) : width,
            reference.Height);
    }

    public static Size FitPageAndRail(Size pageSize, Size desktop, double maxRatio, bool showRail)
    {
        if (!IsUsable(pageSize.Width) || !IsUsable(pageSize.Height))
            return new Size();

        var ratio = IsUsable(maxRatio) && maxRatio <= 1d ? maxRatio : 1d;
        if (ratio <= 0d)
            ratio = 1d;

        if (!IsUsable(desktop.Width) || !IsUsable(desktop.Height))
            return pageSize;

        var rail = showRail ? RailWidth : 0d;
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
