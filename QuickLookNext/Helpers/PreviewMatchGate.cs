using System.Threading;
using System.Threading.Tasks;

namespace QuickLookNext.Helpers;

// Discovery belongs to the process. Cancelling a preview cancels only its wait.
// Serialize asynchronous scans before they enter the synchronous plugin registry
// so the UI never waits on the previous preview's background expansion lock.
internal sealed class PreviewMatchGate
{
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _scan = new(1, 1);

    internal Task Discovery => _ready.Task;
    internal void Publish() => _ready.SetResult();

    internal async Task EnterAsync(CancellationToken token)
    {
        await Discovery.WaitAsync(token).ConfigureAwait(false);
        await _scan.WaitAsync(token).ConfigureAwait(false);
    }

    internal void Exit() => _scan.Release();
}
