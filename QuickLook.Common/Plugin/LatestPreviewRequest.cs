using System.Threading;

namespace QuickLook.Common.Plugin;

/// <summary>One per UI owner. Only its latest request may publish a result.</summary>
public sealed class LatestPreviewRequest
{
    private CancellationTokenSource _current;

    public CancellationToken Begin()
    {
        Invalidate();
        _current = new CancellationTokenSource();
        return _current.Token;
    }

    public bool IsCurrent(CancellationToken request) =>
        _current != null && _current.Token == request && !request.IsCancellationRequested;

    public void Invalidate()
    {
        var previous = _current;
        _current = null;
        if (previous == null)
            return;

        using (previous)
            previous.Cancel();
    }
}
