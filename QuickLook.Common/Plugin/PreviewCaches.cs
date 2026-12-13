using System;
using System.Diagnostics;

namespace QuickLook.Common.Plugin;

/// <summary>Budgets cover retained previews, not the active document or decoder buffers.</summary>
public static class PreviewCaches
{
    public const long MiB = 1024 * 1024;
    public const long ImageBytes = 96 * MiB;
    public const long PdfBytes = 64 * MiB;
    public const long OfficeBytes = 96 * MiB;

    // Only process-lifetime caches subscribe. Never capture a panel or window here.
    public static event Action IdleTrim;

    public static void ReleaseIdle()
    {
        var handlers = IdleTrim;
        if (handlers == null)
            return;
        foreach (Action release in handlers.GetInvocationList())
        {
            try { release(); }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }
    }
}
