// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLook.Plugin.ImageViewer.AnimatedImage;

namespace QuickLook.Tests;

internal sealed class ImageLoadFailurePolicyTests
{
    public void MissingInitialFrameIsReported()
    {
        Assert.True(
            ImageLoadFailurePolicy.ShouldReportInitialFailure(
                hasVisibleImage: false,
                hasAnimator: false,
                canceled: false,
                faulted: false,
                hasResult: false),
            "a decoder that returns no frame must report a visible failure");
    }

    public void FaultedInitialLoadIsReported()
    {
        Assert.True(
            ImageLoadFailurePolicy.ShouldReportInitialFailure(
                hasVisibleImage: false,
                hasAnimator: false,
                canceled: false,
                faulted: true,
                hasResult: false),
            "an unhandled decoder failure must be shown to the user");
    }

    public void AnimationFrameWaitsForTheAnimator()
    {
        Assert.False(
            ImageLoadFailurePolicy.ShouldReportInitialFailure(
                hasVisibleImage: false,
                hasAnimator: true,
                canceled: false,
                faulted: false,
                hasResult: false),
            "animation providers such as WebP fetch their first frame after the null thumbnail");
    }

    public void ExistingOrCanceledContentIsNeverReplacedByAnError()
    {
        Assert.False(
            ImageLoadFailurePolicy.ShouldReportInitialFailure(
                hasVisibleImage: true,
                hasAnimator: false,
                canceled: false,
                faulted: true,
                hasResult: false),
            "a loaded image stays visible");
        Assert.False(
            ImageLoadFailurePolicy.ShouldReportInitialFailure(
                hasVisibleImage: false,
                hasAnimator: false,
                canceled: true,
                faulted: true,
                hasResult: false),
            "a superseded load is not a user-facing failure");
    }
}
