// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.
//
// This program is distributed in the hope that it will be useful,
// but WITHOUT ANY WARRANTY; without even the implied warranty of
// MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
// GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License
// along with this program.  If not, see <http://www.gnu.org/licenses/>.

using System;
using System.Collections.Generic;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.ImageViewer.AnimatedImage;

/// <summary>
/// Small LRU cache for decoded image frames (v1.2.13). Previewing the same
/// image again - or switching back and forth between a few images - used to
/// re-decode the whole file every time, which is exactly where the spinner is
/// most noticeable. Caching the downscaled thumbnail and the first rendered
/// frame makes repeated previews nearly instant. Memory is bounded by both the
/// entry count and estimated decoded bytes.
/// </summary>
internal static class DecodedImageCache
{
    private const int MaxEntries = 24;
    // v3.29.0: halve the worst-case decoded-image retention (~192 MB -> ~96 MB).
    private const long MaxBytes = QuickLook.Common.Plugin.PreviewCaches.ImageBytes;
    private const long MaxSinglePixels = 16L * 1024 * 1024;

    private static readonly object Sync = new();
    private static readonly Dictionary<string, LinkedListNode<Entry>> Map = [];
    private static readonly LinkedList<Entry> Lru = [];
    private static long _bytes;

    static DecodedImageCache() => QuickLook.Common.Plugin.PreviewCaches.IdleTrim += Clear;

    internal static void Clear()
    {
        lock (Sync)
        {
            Map.Clear();
            Lru.Clear();
            _bytes = 0;
        }
    }

    private sealed class Entry
    {
        public required string Key { get; init; }
        public required BitmapSource Source { get; init; }
        public required long Bytes { get; init; }
    }

    public static bool TryGet(string key, out BitmapSource source)
    {
        lock (Sync)
        {
            if (Map.TryGetValue(key, out var node))
            {
                Lru.Remove(node);
                Lru.AddFirst(node);
                source = node.Value.Source;
                return true;
            }
        }

        source = null;
        return false;
    }

    public static void Add(string key, BitmapSource source)
    {
        if (source == null || source.PixelWidth <= 0 || source.PixelHeight <= 0)
            return;

        var pixels = (long)source.PixelWidth * source.PixelHeight;
        if (pixels > MaxSinglePixels)
            return;

        // WIC can return high-depth formats. Charge at least BGRA32, allowing
        // for the display conversion even for indexed and grayscale images.
        long bytes = pixels * Math.Max(4, (source.Format.BitsPerPixel + 7) / 8);
        long budget = QuickLook.Common.Plugin.PreviewCaches.RetentionLimit(MaxBytes);
        if (bytes > budget)
            return;

        // The source must be shareable across threads (it is created on a
        // background decode thread and consumed on the UI thread).
        if (!source.IsFrozen)
        {
            if (!source.CanFreeze)
                return;
            source.Freeze();
        }

        lock (Sync)
        {
            if (Map.TryGetValue(key, out var existing))
            {
                Lru.Remove(existing);
                _bytes -= existing.Value.Bytes;
                Map.Remove(key);
            }

            var node = new LinkedListNode<Entry>(new Entry
            {
                Key = key,
                Source = source,
                Bytes = bytes,
            });
            Map[key] = node;
            Lru.AddFirst(node);
            _bytes += bytes;
            EvictLocked(budget);
        }
    }

    private static void EvictLocked(long budget)
    {
        while (Lru.Count > MaxEntries || _bytes > budget)
        {
            var last = Lru.Last;
            if (last == null)
                break;

            _bytes -= last.Value.Bytes;
            Map.Remove(last.Value.Key);
            Lru.RemoveLast();
        }
    }
}
