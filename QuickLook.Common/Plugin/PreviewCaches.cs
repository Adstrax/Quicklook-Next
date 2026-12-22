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

    // The GC samples system load at collection time. Treat an unavailable
    // reading as normal, and preserve a margin below the runtime's limit.
    internal static bool UnderPressure(long load, long threshold) =>
        threshold > 0 && load >= threshold - threshold / 10;

    public static bool IsUnderPressure
    {
        get
        {
            var info = GC.GetGCMemoryInfo();
            return UnderPressure(info.MemoryLoadBytes, info.HighMemoryLoadThresholdBytes);
        }
    }

    public static long RetentionLimit(long bytes) => IsUnderPressure ? bytes / 2 : bytes;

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
