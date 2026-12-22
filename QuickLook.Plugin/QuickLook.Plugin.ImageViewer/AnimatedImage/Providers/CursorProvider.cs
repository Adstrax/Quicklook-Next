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

using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using PixelFormat = System.Drawing.Imaging.PixelFormat;
using Size = System.Windows.Size;

namespace QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;

/// <summary>
/// Provided for `.cur` and `.ani` cursor file
/// </summary>
internal class CursorProvider : ImageMagickProvider
{
    private readonly object _animationSync = new();
    private CursorAnimation _animation;
    private Task _animationTask;
    private CancellationTokenSource _animationCancellation;
    private WriteableBitmap _animatedBitmap;
    private int _animationGeneration;

    public CursorProvider(Uri path, MetaProvider meta, ContextObject contextObject) : base(path, meta, contextObject)
    {
    }

#if false // Not supporting thumbnails would be better
    public override Task<BitmapSource> GetThumbnail(Size renderSize)
    {
        return new Task<BitmapSource>(() =>
        {
            nint hIcon = IntPtr.Zero;

            try
            {
                hIcon = NativeMethods.ExtractIcon(IntPtr.Zero, Path.LocalPath, 0);

                if (hIcon != IntPtr.Zero)
                {
                    var bitmapSource = Imaging.CreateBitmapSourceFromHIcon(
                        hIcon,
                        Int32Rect.Empty,
                        BitmapSizeOptions.FromEmptyOptions()
                    );

                    bitmapSource.Freeze();
                    return bitmapSource;
                }
            }
            catch (Exception e)
            {
                ProcessHelper.WriteLog(e.ToString());
                return null;
            }
            finally
            {
                if (hIcon != IntPtr.Zero)
                    NativeMethods.DestroyIcon(hIcon);
            }

            return null;
        });
    }
#endif

    public override Task<BitmapSource> GetThumbnail(Size renderSize)
        => GetThumbnail(renderSize, CancellationToken.None);

    public override Task<BitmapSource> GetThumbnail(
        Size renderSize,
        CancellationToken cancellationToken)
    {
        return new Task<BitmapSource>(() => LoadCursorFrame(cancellationToken));
    }

    public override Task<BitmapSource> GetRenderedFrame(int index)
        => GetRenderedFrame(index, CancellationToken.None);

    public override Task<BitmapSource> GetRenderedFrame(
        int index,
        CancellationToken cancellationToken)
    {
        return new Task<BitmapSource>(() => LoadCursorFrame(cancellationToken));
    }

    public override void Pause()
    {
        lock (_animationSync)
        {
            _animationGeneration++;
            _animationCancellation?.Cancel();
        }
    }

    public override void Dispose()
    {
        Pause();
        base.Dispose();
    }

    private BitmapSource LoadCursorFrame(CancellationToken cancellationToken)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Path.LocalPath.EndsWith(".ani", StringComparison.OrdinalIgnoreCase))
                return StartAnimatedCursor(cancellationToken);

            using var bitmap = CursorAnimationDecoder.DecodeShellIcon(Path.LocalPath);
            cancellationToken.ThrowIfCancellationRequested();
            var frame = bitmap.ToWriteableBitmap();
            frame.Freeze();
            return frame;
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception e)
        {
            ProcessHelper.WriteLog(e.ToString());
            return null;
        }
    }

    private WriteableBitmap StartAnimatedCursor(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_animationSync)
        {
            if (_animationTask is { IsCompleted: false } && _animatedBitmap != null)
                return _animatedBitmap;

            CursorAnimation animation = null;
            try
            {
                var data = CursorAnimationDecoder.ReadFile(Path.LocalPath, cancellationToken);
                animation = CreateAnimation(data, cancellationToken);
                var writeableBitmap = Application.Current.Dispatcher.Invoke(
                    () => animation.Frames[animation.Steps[0].IconIndex].ToWriteableBitmap());

                cancellationToken.ThrowIfCancellationRequested();

                _animationCancellation?.Cancel();

                var generation = ++_animationGeneration;
                var stop = new CancellationTokenSource();
                _animation = animation;
                _animatedBitmap = writeableBitmap;
                _animationCancellation = stop;
                _animationTask = RunAnimationAsync(
                    animation, writeableBitmap, generation, stop.Token);

                animation = null;
                return writeableBitmap;
            }
            finally
            {
                animation?.Dispose();
            }
        }
    }

    private async Task RunAnimationAsync(
        CursorAnimation animation,
        WriteableBitmap writeableBitmap,
        int generation,
        CancellationToken cancellationToken)
    {
        try
        {
            for (var index = 1; ; index = (index + 1) % animation.Frames.Count)
            {
                var step = animation.Steps[index];
                await Task.Delay(step.Duration, cancellationToken).ConfigureAwait(false);

                await writeableBitmap.Dispatcher.InvokeAsync(() =>
                {
                    if (generation != _animationGeneration || cancellationToken.IsCancellationRequested)
                        return;

                    animation.Frames[step.IconIndex].CopyToWriteableBitmap(writeableBitmap);
                });
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception e)
        {
            ProcessHelper.WriteLog(e.ToString());
        }
        finally
        {
            lock (_animationSync)
            {
                if (ReferenceEquals(_animation, animation))
                    _animation = null;
            }

            animation.Dispose();
        }
    }

    private static CursorAnimation CreateAnimation(
        CursorAnimationData data,
        CancellationToken cancellationToken)
    {
        var decoded = new List<Bitmap>(data.Icons.Count);
        var sourceIndexes = new List<int>(data.Icons.Count);

        try
        {
            for (var index = 0; index < data.Icons.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    decoded.Add(CursorAnimationDecoder.DecodeIcon(data.Icons[index]));
                    sourceIndexes.Add(index);
                }
                catch (Exception e)
                {
                    ProcessHelper.WriteLog(e.ToString());
                }
            }

            if (decoded.Count == 0)
                throw new InvalidDataException("None of the animated-cursor frames could be decoded.");

            var remap = new Dictionary<int, int>();
            for (var index = 0; index < sourceIndexes.Count; index++)
                remap[sourceIndexes[index]] = index;

            var steps = data.Steps
                .Where(step => remap.ContainsKey(step.IconIndex))
                .Select(step => new CursorAnimationStep(remap[step.IconIndex], step.Duration))
                .ToList();

            if (steps.Count == 0)
                steps.Add(new CursorAnimationStep(0, TimeSpan.FromMilliseconds(10)));

            return new CursorAnimation(decoded, steps);
        }
        catch
        {
            foreach (var bitmap in decoded)
                bitmap.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Load a cursor without blocking the UI thread indefinitely.
    /// <see cref="Cursor"/> construction can hang after some Windows updates.
    /// </summary>
    public static Cursor GetCursor(string path)
    {
        Cursor result = null;
        Exception error = null;

        var thread = new Thread(() =>
        {
            try
            {
                result = new Cursor(path);
            }
            catch (Exception e)
            {
                error = e;
            }
        })
        {
            IsBackground = true,
            Name = "QuickLook.CursorLoader"
        };

        try
        {
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();

            if (!thread.Join(TimeSpan.FromSeconds(2)))
            {
                ProcessHelper.WriteLog(
                    $"Timed out loading cursor '{path}'. " +
                    "This may be caused by a Windows update affecting cursor handling.");
                return null;
            }
        }
        catch (Exception e)
        {
            ProcessHelper.WriteLog(e.ToString());
            return null;
        }

        if (error != null)
            ProcessHelper.WriteLog(error.ToString());

        return result;
    }
}

internal sealed class CursorAnimation : IDisposable
{
    public CursorAnimation(IReadOnlyList<Bitmap> frames, IReadOnlyList<CursorAnimationStep> steps)
    {
        Frames = frames;
        Steps = steps;
    }

    public IReadOnlyList<Bitmap> Frames { get; }
    public IReadOnlyList<CursorAnimationStep> Steps { get; }

    public void Dispose()
    {
        foreach (var frame in Frames)
            frame.Dispose();
    }
}

file static class Extension
{
    public static WriteableBitmap ToWriteableBitmap(this Bitmap bitmap)
    {
        if (bitmap == null) throw new ArgumentNullException(nameof(bitmap));

        var width = bitmap.Width;
        var height = bitmap.Height;
        var writeableBitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);

        var bitmapData = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);

        try
        {
            writeableBitmap.Lock();
            unsafe
            {
                Buffer.MemoryCopy(
                    source: bitmapData.Scan0.ToPointer(),
                    destination: writeableBitmap.BackBuffer.ToPointer(),
                    destinationSizeInBytes: writeableBitmap.BackBufferStride * height,
                    sourceBytesToCopy: bitmapData.Stride * height);
            }

            writeableBitmap.AddDirtyRect(new Int32Rect(0, 0, width, height));
        }
        finally
        {
            bitmap.UnlockBits(bitmapData);
            writeableBitmap.Unlock();
        }

        return writeableBitmap;
    }

    public static void CopyToWriteableBitmap(this Bitmap bitmap, WriteableBitmap writeableBitmap)
    {
        var width = bitmap.Width;
        var height = bitmap.Height;

        var bitmapData = bitmap.LockBits(
            new Rectangle(0, 0, width, height),
            ImageLockMode.ReadOnly,
            PixelFormat.Format32bppArgb);

        try
        {
            writeableBitmap.Lock();
            unsafe
            {
                Buffer.MemoryCopy(
                    source: bitmapData.Scan0.ToPointer(),
                    destination: writeableBitmap.BackBuffer.ToPointer(),
                    destinationSizeInBytes: writeableBitmap.BackBufferStride * height,
                    sourceBytesToCopy: bitmapData.Stride * height);
            }

            writeableBitmap.AddDirtyRect(new Int32Rect(0, 0, width, height));
        }
        finally
        {
            bitmap.UnlockBits(bitmapData);
            writeableBitmap.Unlock();
        }
    }
}
