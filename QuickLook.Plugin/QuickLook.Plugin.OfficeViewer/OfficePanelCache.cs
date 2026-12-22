// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLook.Plugin.Shared;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace QuickLook.Plugin.OfficeViewer;

/// <summary>
/// v6.1.2: keeps the expensive result of reading a Word document or PowerPoint
/// deck between previews. Side-button switching used to parse the same file again
/// every time it came back on screen.
/// <para>
/// Entries are keyed by the full path and validated against the file's length and
/// timestamp, so editing or replacing a document cannot serve the old page. The
/// cache stores its own copy of the pictures; a panel always receives a fresh
/// folder it can delete when it closes, which keeps cache eviction independent of
/// whichever preview happens to be visible.
/// </para>
/// </summary>
internal static class OfficePanelCache
{
    private const int MaxEntries = 8;
    private const long MaxBytes = QuickLook.Common.Plugin.PreviewCaches.OfficeBytes;

    static OfficePanelCache() => QuickLook.Common.Plugin.PreviewCaches.IdleTrim += Clear;
    private const long MaxSingleBytes = 48L * 1024 * 1024;

    private static readonly BoundedFileCache<OfficePanelContent> Cache =
        new(MaxEntries, MaxBytes, EstimateSize, MaxSingleBytes, OnEvicted);

    private static readonly object PendingSync = new();
    private static readonly Dictionary<string, PendingBuild> Pending =
        new(StringComparer.OrdinalIgnoreCase);

    private sealed class PendingBuild
    {
        internal readonly TaskCompletionSource<OfficePanelContent> Completion =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal readonly CancellationTokenSource Stop = new();
        internal int Consumers;
        internal int Readers;
        internal string SharedFolder;

        internal void ReleaseReader()
        {
            lock (PendingSync)
            {
                if (--Readers != 0)
                    return;
            }
            OfficeImageStore.Cleanup(SharedFolder);
        }
    }

    private static int _waiting;

    internal static int WaitingCountForTests => Volatile.Read(ref _waiting);

    /// <summary>
    /// v6.1.3: false while the host is in low memory mode. Panels still parse
    /// into their own folder, but nothing is published for a later preview, so
    /// closing the preview really does return the memory.
    /// </summary>
    internal static bool RetainAcrossPreviews { get; set; } = true;

    /// <summary>
    /// Returns a panel-owned result. <paramref name="build"/> receives a fresh
    /// folder for this preview's pictures and runs at most once per file version
    /// even when two previews request it at the same time.
    /// </summary>
    internal static OfficePanelContent Get(
        string path,
        Func<string, OfficePanelContent> build)
    {
        ArgumentNullException.ThrowIfNull(build);
        return Get(path, (folder, _) => build(folder), CancellationToken.None);
    }

    internal static OfficePanelContent Get(
        string path,
        Func<string, CancellationToken, OfficePanelContent> build,
        CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(path))
            throw new ArgumentNullException(nameof(path));
        if (build is null)
            throw new ArgumentNullException(nameof(build));

        string fullPath;
        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch
        {
            return BuildUncached(path, folder => build(folder, cancellation));
        }

        if (!FileCacheStamp.TryCapture(fullPath, out var stamp))
            return BuildUncached(fullPath, folder => build(folder, cancellation));

        if (Cache.TryGet(fullPath, stamp, out var cached))
        {
            var copy = CopyForPanel(cached, cancellation);
            if (copy is not null)
                return copy;

            Cache.Remove(fullPath);
        }

        var pendingKey =
            $"{fullPath}\n{stamp.Length}\n{stamp.LastWriteTimeUtcTicks}";
        PendingBuild pending;
        var leader = false;

        lock (PendingSync)
        {
            if (!Pending.TryGetValue(pendingKey, out pending))
            {
                pending = new PendingBuild();
                Pending[pendingKey] = pending;
                leader = true;
            }
            pending.Consumers++;
            if (!leader)
                pending.Readers++;
        }

        var completion = pending.Completion;
        // Leaving one panel must not cancel another panel's copy of this document.
        using var registration = cancellation.Register(() =>
        {
            lock (PendingSync)
            {
                if (--pending.Consumers != 0 || completion.Task.IsCompleted)
                    return;
                if (Pending.GetValueOrDefault(pendingKey) == pending)
                    Pending.Remove(pendingKey);
                pending.Stop.Cancel();
            }
        });

        if (!leader)
        {
            Interlocked.Increment(ref _waiting);
            try
            {
                var shared = completion.Task.WaitAsync(cancellation).GetAwaiter().GetResult();
                cancellation.ThrowIfCancellationRequested();
                if (shared is null)
                    return null;

                return CopyForPanel(shared, cancellation) ?? BuildUncached(fullPath, folder => build(folder, cancellation));
            }
            finally
            {
                Interlocked.Decrement(ref _waiting);
                pending.ReleaseReader();
            }
        }

        try
        {
            var folder = OfficeImageStore.CreateFolder();
            OfficePanelContent content;
            try
            {
                pending.Stop.Token.ThrowIfCancellationRequested();
                content = build(folder, pending.Stop.Token);
                pending.Stop.Token.ThrowIfCancellationRequested();
            }
            catch
            {
                OfficeImageStore.Cleanup(folder);
                throw;
            }

            if (content is null)
            {
                OfficeImageStore.Cleanup(folder);
                completion.TrySetResult(null);
                return null;
            }

            Publish(fullPath, stamp, content, pending.Stop.Token);
            // Close admission before handing the result to a panel. Readers keep
            // the original until they finish copying, even if the leader closes.
            bool shared;
            lock (PendingSync)
            {
                if (Pending.GetValueOrDefault(pendingKey) == pending)
                    Pending.Remove(pendingKey);
                shared = pending.Readers > 0;
                if (shared)
                {
                    pending.Readers++;
                    pending.SharedFolder = folder;
                }
            }
            completion.TrySetResult(content);
            if (!shared)
                return content;

            try
            {
                cancellation.ThrowIfCancellationRequested();
                return CopyForPanel(content, cancellation) ?? BuildUncached(fullPath, folder => build(folder, cancellation));
            }
            finally
            {
                pending.ReleaseReader();
            }
        }
        catch (OperationCanceledException) when (pending.Stop.IsCancellationRequested)
        {
            completion.TrySetCanceled(cancellation);
            throw new OperationCanceledException(cancellation);
        }
        catch (Exception e)
        {
            completion.TrySetException(e);
            throw;
        }
        finally
        {
            lock (PendingSync)
            {
                if (Pending.GetValueOrDefault(pendingKey) == pending)
                    Pending.Remove(pendingKey);
                pending.Stop.Dispose();
            }
        }
    }

    private static OfficePanelContent CopyForPanel(OfficePanelContent content, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        if (content is null || string.IsNullOrEmpty(content.ImageFolder))
            return content;

        var folder = OfficeImageStore.CreateFolder();
        if (OfficeImageStore.TryCloneFiles(content.ImageFolder, folder, cancellation) &&
            !cancellation.IsCancellationRequested)
            return content.WithImageFolder(folder);

        OfficeImageStore.Cleanup(folder);
        cancellation.ThrowIfCancellationRequested();
        return null;
    }

    private static OfficePanelContent BuildUncached(
        string path,
        Func<string, OfficePanelContent> build)
    {
        var folder = OfficeImageStore.CreateFolder();
        try
        {
            var content = build(folder);
            if (content is null)
                OfficeImageStore.Cleanup(folder);
            return content;
        }
        catch
        {
            OfficeImageStore.Cleanup(folder);
            throw;
        }
    }

    /// <summary>
    /// Publishes a private copy of the parse result. The original folder stays
    /// owned by the panel, so it follows the existing disposal path.
    /// </summary>
    private static void Publish(
        string path,
        FileCacheStamp stamp,
        OfficePanelContent content,
        CancellationToken cancellation)
    {
        if (!RetainAcrossPreviews || cancellation.IsCancellationRequested ||
            QuickLook.Common.Plugin.PreviewCaches.IsUnderPressure)
            return;

        // A failed parse is useful only to the panel that requested it. Caching
        // it would prevent a repaired fallback or a later retry from running.
        if (content.RenderError is not null)
            return;

        // Do not cache a file that changed while it was being parsed.
        if (!FileCacheStamp.TryCapture(path, out var current) || current != stamp)
            return;

        string cacheFolder = null;
        OfficePanelContent cached;

        // Avoid creating a second picture tree for an entry that cannot fit.
        long textBytes = EstimateTextBytes(content);
        if (textBytes > MaxSingleBytes)
            return;

        if (HasFiles(content.ImageFolder))
        {
            cacheFolder = OfficeImageStore.CreateCacheFolder();
            if (!OfficeImageStore.TryCloneFiles(content.ImageFolder, cacheFolder, cancellation, MaxSingleBytes - textBytes))
            {
                OfficeImageStore.Cleanup(cacheFolder);
                return;
            }

            cached = content.WithImageFolder(cacheFolder);
        }
        else
        {
            // The HTML is still worth keeping, and a page without pictures
            // does not need an image directory.
            cached = content.WithImageFolder(null);
        }

        if (!Cache.Set(path, stamp, cached) && cacheFolder is not null)
            OfficeImageStore.Cleanup(cacheFolder);
    }

    private static bool HasFiles(string folder)
    {
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
            return false;

        try
        {
            return Directory.EnumerateFiles(folder).Any();
        }
        catch
        {
            return false;
        }
    }

    // The retained strings are UTF-16. Counting code units avoids encoding
    // multi-megabyte HTML just to decide whether the cache can hold it.
    internal static long EstimateTextBytes(OfficePanelContent content)
    {
        long chars = content.Html?.Length ?? 0;
        foreach (var entry in content.Navigation ?? [])
        {
            chars += entry.Label?.Length ?? 0;
            chars += entry.Target?.Length ?? 0;
        }
        return chars * sizeof(char);
    }

    private static long EstimateSize(OfficePanelContent content)
    {
        long bytes = EstimateTextBytes(content);
        if (!string.IsNullOrEmpty(content.ImageFolder))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(content.ImageFolder))
                    bytes += new FileInfo(file).Length;
            }
            catch (Exception)
            {
                // The estimate is advisory; the HTML is still a useful size.
            }
        }

        return Math.Max(1, bytes);
    }

    private static void OnEvicted(OfficePanelContent content)
        => OfficeImageStore.Cleanup(content?.ImageFolder);

    /// <summary>Drops every parsed panel and releases its picture folder.</summary>
    // A trim must never orphan in-flight builds or reset live reader counts.
    internal static void Clear() => Cache.Clear();

    internal static void ResetForTests()
    {
        RetainAcrossPreviews = true;
        Clear();
        lock (PendingSync)
            Pending.Clear();
        Interlocked.Exchange(ref _waiting, 0);
    }
}
