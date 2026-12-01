// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLookNext.Helpers;

namespace QuickLook.Tests;

internal class BusyIndicatorPolicyTests
{
    public void AFastPreviewNeverShowsTheSpinner()
    {
        Assert.False(BusyIndicatorPolicy.ShouldShow(
            isBusy: true,
            pluginAllowsIndicator: true,
            BusyIndicatorPolicy.DelayMilliseconds - 1),
            "work that finishes before the threshold must stay visually uninterrupted");
    }

    public void ASlowPreviewShowsTheSpinnerAtTheThreshold()
    {
        Assert.True(BusyIndicatorPolicy.ShouldShow(
            isBusy: true,
            pluginAllowsIndicator: true,
            BusyIndicatorPolicy.DelayMilliseconds),
            "a preview still loading at the threshold needs progress feedback");
    }

    public void APluginCanKeepTheSpinnerHidden()
    {
        Assert.False(BusyIndicatorPolicy.ShouldShow(
            isBusy: true,
            pluginAllowsIndicator: false,
            5_000),
            "the plugin's explicit choice wins, even for a slow preview");
    }

    public void FinishedOrInvalidWorkDoesNotShowTheSpinner()
    {
        Assert.False(BusyIndicatorPolicy.ShouldShow(
            isBusy: false,
            pluginAllowsIndicator: true,
            5_000),
            "a ready preview is not busy");
        Assert.False(BusyIndicatorPolicy.ShouldShow(
            isBusy: true,
            pluginAllowsIndicator: true,
            -1),
            "an invalid elapsed time cannot reveal the spinner");
    }
}
