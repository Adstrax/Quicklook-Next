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

    internal void Open()
    {
        _idle.Invalidate();
        _active++;
    }

    internal CancellationToken? Close()
    {
        if (_active == 0 || --_active != 0)
            return null;
        return _idle.Begin();
    }

    internal async Task ReleaseWhenIdleAsync(Dispatcher dispatcher)
    {
        if (Close() is not { } token)
            return;
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
            await dispatcher.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested || !LowMemoryMode.WillReleaseMemory)
                    return;

                PreviewCaches.ReleaseIdle();
                // Collect once after the burst, never on every file switch.
                _ = Task.Run(() =>
                {
                    if (!token.IsCancellationRequested && GC.GetGCMemoryInfo().HeapSizeBytes >= 64 * PreviewCaches.MiB)
                        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                }, token);
            }, DispatcherPriority.ApplicationIdle, token);
        }
        catch (OperationCanceledException) { }
    }
}
