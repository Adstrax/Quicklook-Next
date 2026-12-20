using QuickLook.Common.Plugin;
using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace QuickLookNext.Helpers;

// One lease per real preview window, including pinned and detached windows.
// Warm, off-screen windows never acquire a lease. All transitions are on the UI thread.
internal sealed class PreviewIdle
{
    internal static readonly PreviewIdle Shared = new();
    private readonly LatestPreviewRequest _idle = new();
    private int _active;
    private bool _hadPreview;
    private TaskCompletionSource _resume;

    // Keep the ordinary startup head start. Once the user closes the last
    // preview, don't load more plugin families into a cooling session.
    internal Task WaitForWarmUpAsync(bool releaseMemory)
    {
        if (!releaseMemory || !_hadPreview || _active > 0)
            return Task.CompletedTask;
        return (_resume ??= new(TaskCreationOptions.RunContinuationsAsynchronously)).Task;
    }

    // Matching can take longer than the remaining idle deadline. Cancel it
    // before the first assembly load, without counting a window twice.
    internal void PreviewRequested() => _idle.Invalidate();

    internal void Open()
    {
        PreviewRequested();
        _hadPreview = true;
        _active++;
        _resume?.TrySetResult();
        _resume = null;
    }

    internal CancellationToken? Close()
    {
        if (_active == 0 || --_active != 0)
            return null;
        return _idle.Begin();
    }

    internal Task ReleaseWhenIdleAsync(Dispatcher dispatcher) =>
        Close() is { } token ? ReleaseAsync(dispatcher, token) : Task.CompletedTask;

    // Sample panels can populate caches even when no real window ever opened.
    // Never postpone a real close deadline or release a live preview's caches.
    internal CancellationToken? BeginWarmUpRelease() =>
        _active == 0 && !_hadPreview ? _idle.Begin() : null;

    internal Task AfterWarmUpAsync(Dispatcher dispatcher) =>
        BeginWarmUpRelease() is { } token ? ReleaseAsync(dispatcher, token) : Task.CompletedTask;

    // A recent collection may have freed the objects but retained large heap segments.
    internal static bool ShouldCompact(long allocated, long committed) =>
        Math.Max(allocated, committed) >= 64 * PreviewCaches.MiB;

    private static async Task ReleaseAsync(Dispatcher dispatcher, CancellationToken token)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(PreviewCaches.IsUnderPressure ? 5 : 15), token)
                .ConfigureAwait(false);
            await dispatcher.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested ||
                    (!LowMemoryMode.WillReleaseMemory && !PreviewCaches.IsUnderPressure))
                    return;

                PreviewCaches.ReleaseIdle();
                // Collect once after the burst, never on every file switch.
                _ = Task.Run(() =>
                {
                    if (!token.IsCancellationRequested && ShouldCompact(
                            GC.GetTotalMemory(false), GC.GetGCMemoryInfo().TotalCommittedBytes))
                        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                }, token);
            }, DispatcherPriority.ApplicationIdle, token);
        }
        catch (OperationCanceledException) { }
    }
}
