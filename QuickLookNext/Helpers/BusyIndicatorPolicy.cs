// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

namespace QuickLookNext.Helpers;

/// <summary>
/// Keeps the spinner out of the first few hundred milliseconds of a preview. Most files render
/// before that threshold, so showing the animation immediately made perfectly normal previews
/// look slower and caused a visible flash. A genuinely slow preview still receives an indicator.
/// </summary>
internal static class BusyIndicatorPolicy
{
    internal const int DelayMilliseconds = 300;

    internal static bool ShouldShow(
        bool isBusy,
        bool pluginAllowsIndicator,
        int elapsedMilliseconds)
        => isBusy &&
           pluginAllowsIndicator &&
           elapsedMilliseconds >= DelayMilliseconds;
}
