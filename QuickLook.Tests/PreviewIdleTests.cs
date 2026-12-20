using QuickLook.Common.Plugin;
using QuickLookNext.Helpers;
using System;

namespace QuickLook.Tests;

internal class PreviewIdleTests
{
    public void PressureUsesTheRuntimeLimitAndAllowsMissingSamples()
    {
        Assert.False(PreviewCaches.UnderPressure(100, 0), "no sample");
        Assert.False(PreviewCaches.UnderPressure(899, 1000), "below margin");
        Assert.True(PreviewCaches.UnderPressure(900, 1000), "at margin");
        Assert.True(PreviewCaches.UnderPressure(long.MaxValue, long.MaxValue), "no overflow");
    }

    public void IdleCompactionIncludesRetainedSegments()
    {
        const long limit = 64L * 1024 * 1024;
        Assert.False(PreviewIdle.ShouldCompact(0, limit - 1), "small heap");
        Assert.True(PreviewIdle.ShouldCompact(0, limit), "retained segments");
        Assert.True(PreviewIdle.ShouldCompact(limit, 0), "allocations since last GC");
    }

    public void WarmUpPausesOnlyAfterTheLastRealPreviewCloses()
    {
        var idle = new PreviewIdle();
        Assert.True(idle.WaitForWarmUpAsync(true).IsCompleted, "fresh startup");
        idle.Open();
        idle.Open();
        idle.Close();
        Assert.True(idle.WaitForWarmUpAsync(true).IsCompleted, "pinned window");
        idle.Close();
        var pending = idle.WaitForWarmUpAsync(true);
        Assert.False(pending.IsCompleted, "no new sample while idle");
        Assert.True(idle.WaitForWarmUpAsync(false).IsCompleted, "keep-warm mode");
        idle.Open();
        Assert.True(pending.IsCompleted, "resume after reopening");
        idle.Close();
        Assert.False(idle.WaitForWarmUpAsync(true).IsCompleted, "next idle window pauses again");
    }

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

    public void MatchingCancelsTrimWithoutOpeningAnExtraLease()
    {
        var idle = new PreviewIdle();
        idle.Open();
        var close = idle.Close().Value;
        idle.PreviewRequested();
        Assert.True(close.IsCancellationRequested, "matching gets priority");
        idle.Open();
        Assert.True(idle.Close().HasValue, "one real window acquired");
    }

    public void WarmUpWaitsForQuietEvenDuringLongBursts()
    {
        Assert.Equal(0, PreviewWarmUp.QuietDelayMs(100, 0), "no requests");
        Assert.Equal(1150, PreviewWarmUp.QuietDelayMs(50000, 49950), "recent input wins");
        Assert.Equal(0, PreviewWarmUp.QuietDelayMs(51200, 50000), "quiet window elapsed");
    }
}
