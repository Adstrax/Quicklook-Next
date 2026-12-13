using QuickLookNext.Helpers;
using System.Threading;

namespace QuickLook.Tests;

internal class PreviewMatchGateTests
{
    public void CancelledStartupRequestDoesNotCancelDiscovery()
    {
        var gate = new PreviewMatchGate();
        using var source = new CancellationTokenSource();
        var request = gate.EnterAsync(source.Token);
        Assert.False(request.IsCompleted, "wait until plugins are published");
        source.Cancel();
        Assert.True(SpinWait.SpinUntil(() => request.IsCanceled, 2000), "close cancels wait");
        gate.Publish();
        Assert.True(gate.EnterAsync(default).IsCompletedSuccessfully, "warm path stays synchronous");
        gate.Exit();
    }

    public void SupersededRequestSkipsBusyRegistry()
    {
        var gate = new PreviewMatchGate();
        gate.Publish();
        gate.EnterAsync(default).GetAwaiter().GetResult();
        using var source = new CancellationTokenSource();
        var stale = gate.EnterAsync(source.Token);
        Assert.False(stale.IsCompleted, "previous scan still owns registry");
        source.Cancel();
        Assert.True(SpinWait.SpinUntil(() => stale.IsCanceled, 2000), "stale scan dropped");
        var latest = gate.EnterAsync(default);
        gate.Exit();
        Assert.True(latest.Wait(2000), "latest scan proceeds");
        gate.Exit();
    }
}
