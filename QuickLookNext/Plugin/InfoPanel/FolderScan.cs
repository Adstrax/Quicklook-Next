using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Enumeration;
using System.Threading;
using System.Threading.Tasks;

namespace QuickLook.Plugin.InfoPanel;

internal readonly record struct FolderTotals(long Directories, long Files, long Bytes);

internal static class FolderScan
{
    internal static FolderTotals Count(string root, Func<bool> stopped, bool parallel)
    {
        if (!parallel) return Walk(root, stopped, null);

        // Only split at the root. Workers never recursively schedule additional tasks.
        var children = new Stack<string>();
        var total = Walk(root, stopped, children);
        if (stopped()) return default;
        if (children.Count == 0) return total;
        var paths = children.ToArray();
        var workers = paths.Length >= 4 ? Math.Min(4, Environment.ProcessorCount) : 1;
        var parts = new FolderTotals[workers];
        int next = -1;
        void ScanWorker(int worker)
        {
            long directories = 0, files = 0, bytes = 0;
            while (!stopped())
            {
                int i = Interlocked.Increment(ref next);
                if (i >= paths.Length) break;
                var part = Walk(paths[i], stopped, null);
                directories += part.Directories;
                files += part.Files;
                bytes += part.Bytes;
            }
            parts[worker] = new(directories, files, bytes);
        }

        if (workers == 1)
            ScanWorker(0);
        else
            Parallel.For(0, workers, ScanWorker);
        if (stopped()) return default;
        foreach (var part in parts)
            total = new(total.Directories + part.Directories, total.Files + part.Files, total.Bytes + part.Bytes);
        return total;
    }

    private static FolderTotals Walk(string root, Func<bool> stopped, Stack<string> children)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        long directories = 0, files = 0, bytes = 0;
        var options = new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true };
        while (stack.TryPop(out var path))
        {
            if (stopped()) return default;
            try
            {
                var entries = new FileSystemEnumerable<(bool Directory, string Child, long Length)>(
                    path, static (ref FileSystemEntry e) =>
                        (e.IsDirectory, e.IsDirectory && (e.Attributes & FileAttributes.ReparsePoint) == 0
                            ? e.ToFullPath() : null, e.Length), options);
                int i = 0;
                foreach (var entry in entries)
                {
                    if ((i++ & 127) == 0 && stopped()) return default;
                    if (entry.Directory)
                    {
                        directories++;
                        if (entry.Child != null) (children ?? stack).Push(entry.Child);
                    }
                    else
                    {
                        files++;
                        bytes += entry.Length;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A subtree may disappear or become inaccessible during enumeration.
            }
        }
        return new(directories, files, bytes);
    }
}
