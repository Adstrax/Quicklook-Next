using QuickLook.Common.Plugin;
using QuickLookNext.Helpers;
using System;

namespace QuickLook.Tests;

internal class PreviewIdleTests
{
    public void OnlyLastWindowSchedulesTrimAndReopeningCancelsIt()
    {
        var idle = new PreviewIdle();
        idle.Open();
        idle.Open();
        Assert.False(idle.Close().HasValue, "pinned preview still active");
        var token = idle.Close().Value;
        Assert.False(token.IsCancellationRequested, "last window closed");
        idle.Open();
        Assert.True(token.IsCancellationRequested, "old timer cancelled");
        Assert.True(idle.Close().HasValue, "next session gets a new timer");
        Assert.False(idle.Close().HasValue, "duplicate close ignored");
    }

    public void FailureDoesNotPreventOtherCachesFromTrimming()
    {
        int count = 0;
        void Fail() => throw new InvalidOperationException();
        void Trim() => count++;
        PreviewCaches.IdleTrim += Fail;
        PreviewCaches.IdleTrim += Trim;
        try
        {
            PreviewCaches.ReleaseIdle();
            Assert.Equal(1, count, "remaining caches still released");
        }
        finally
        {
            PreviewCaches.IdleTrim -= Fail;
            PreviewCaches.IdleTrim -= Trim;
        }
    }

    public void WarmUpTrimYieldsToRealWindowsAndExistingCloseTimers()
    {
        var idle = new PreviewIdle();
        var warm = idle.BeginWarmUpRelease().Value;
        idle.Open();
        Assert.True(warm.IsCancellationRequested, "real preview cancels sample trim");
        Assert.False(idle.BeginWarmUpRelease().HasValue, "active window protected");
        var close = idle.Close().Value;
        Assert.False(idle.BeginWarmUpRelease().HasValue, "keep the existing close deadline");
        Assert.False(close.IsCancellationRequested, "close still trims");
    }

    public void WarmUpWaitsForQuietEvenDuringLongBursts()
    {
        Assert.Equal(0, PreviewWarmUp.QuietDelayMs(100, 0), "no requests");
        Assert.Equal(1150, PreviewWarmUp.QuietDelayMs(50000, 49950), "recent input wins");
        Assert.Equal(0, PreviewWarmUp.QuietDelayMs(51200, 50000), "quiet window elapsed");
    }
}
