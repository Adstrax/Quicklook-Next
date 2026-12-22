// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using ImageMagick;
using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.ImageViewer.Helpers;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;

/// <summary>
/// Decodes static WebP through the regular ImageMagick path and installs a WPF frame animator
/// for multi-frame files. Encoded PNG frame data stays in memory; only the frame currently needed
/// by the viewer is decoded, so closing or switching the preview does not leave a playback thread
/// and a second set of full-size GDI bitmaps behind.
/// </summary>
internal sealed class WebPProvider : ImageMagickProvider
{
    private readonly object _sync = new();
    private List<WebPFrame> _frames;
    private Size _naturalSize;
    private bool _animationFailed;
    private bool _disposed;
    private bool _prepared;

    public WebPProvider(Uri path, MetaProvider meta, ContextObject contextObject)
        : base(path, meta, contextObject)
    {
    }

    public override Task<BitmapSource> GetThumbnail(Size renderSize)
        => GetThumbnail(renderSize, CancellationToken.None);

    public override Task<BitmapSource> GetThumbnail(
        Size renderSize, CancellationToken cancellationToken)
    {
        return new Task<BitmapSource>(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsDisposed)
                return null;

            try
            {
                if (PrepareAnimation())
                    return DecodeFrame(
                        _frames[0].PngData, renderSize, _naturalSize, cancellationToken);
            }
            catch (Exception e)
            {
                ProcessHelper.WriteLog(e.ToString());
                ResetAnimation();
            }

            return GetStaticThumbnail(renderSize, cancellationToken);
        });
    }

    public override Task<BitmapSource> GetRenderedFrame(int index)
        => GetRenderedFrame(index, CancellationToken.None);

    public override Task<BitmapSource> GetRenderedFrame(
        int index, CancellationToken cancellationToken)
    {
        return new Task<BitmapSource>(() =>
        {
            if (cancellationToken.IsCancellationRequested || IsDisposed)
                return null;

            try
            {
                if (!PrepareAnimation() || _animationFailed)
                    return GetStaticFrame(index, cancellationToken);

                if (index < 0 || index >= _frames.Count)
                    return null;

                return DecodeFrame(
                    _frames[index].PngData,
                    DecodePixelLimit.Limit(_naturalSize),
                    _naturalSize,
                    cancellationToken);
            }
            catch (Exception e)
            {
                ProcessHelper.WriteLog(e.ToString());
                _animationFailed = true;
                return null;
            }
        });
    }

    public override void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _frames = null;
        }

        base.Dispose();
    }

    private bool PrepareAnimation()
    {
        lock (_sync)
        {
            if (_prepared)
                return _frames is { Count: > 1 };

            _prepared = true;
            using var collection = new MagickImageCollection(Path.LocalPath);
            if (collection.Count <= 1)
                return false;

            collection.Coalesce();
            var frames = new List<WebPFrame>(collection.Count);
            var animator = new Int32AnimationUsingKeyFrames
            {
                RepeatBehavior = RepeatBehavior.Forever,
            };
            var wallclock = TimeSpan.Zero;

            for (var index = 0; index < collection.Count; index++)
            {
                var image = collection[index];
                var delay = TimeSpan.FromMilliseconds(
                    WebPFrameTiming.NormalizeDelayMilliseconds(image.AnimationDelay));
                image.Format = MagickFormat.Png;
                frames.Add(new WebPFrame(image.ToByteArray(), delay));
                animator.KeyFrames.Add(
                    new DiscreteInt32KeyFrame(index, KeyTime.FromTimeSpan(wallclock)));
                wallclock += delay;
            }

            _naturalSize = new Size(collection[0].Width, collection[0].Height);
            _frames = frames;
            _animationFailed = false;
            Animator = animator;
            return frames.Count > 1;
        }
    }

    private void ResetAnimation()
    {
        lock (_sync)
        {
            _frames = null;
            _animationFailed = true;
            Animator = null;
        }
    }

    private BitmapSource GetStaticThumbnail(
        Size renderSize, CancellationToken cancellationToken)
    {
        var task = base.GetThumbnail(renderSize, cancellationToken);
        task.Start();
        return task.GetAwaiter().GetResult();
    }

    private BitmapSource GetStaticFrame(
        int index, CancellationToken cancellationToken)
    {
        var task = base.GetRenderedFrame(index, cancellationToken);
        task.Start();
        return task.GetAwaiter().GetResult();
    }

    private static BitmapSource DecodeFrame(
        byte[] pngData,
        Size requestedSize,
        Size naturalSize,
        CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
            return null;

        using var stream = new MemoryStream(pngData, writable: false);
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;

        var decodeSize = RequestedDecodeSize(requestedSize, naturalSize);
        if (!decodeSize.IsEmpty)
        {
            image.DecodePixelWidth = Math.Max(1, (int)Math.Round(decodeSize.Width));
            image.DecodePixelHeight = Math.Max(1, (int)Math.Round(decodeSize.Height));
        }

        image.EndInit();
        ImageHelper.DpiHack(image);
        image.Freeze();
        return cancellationToken.IsCancellationRequested ? null : image;
    }

    private static Size RequestedDecodeSize(Size requested, Size natural)
    {
        if (requested.IsEmpty ||
            requested.Width <= 0d ||
            requested.Height <= 0d ||
            double.IsNaN(requested.Width) ||
            double.IsNaN(requested.Height))
            return Size.Empty;

        if (natural.IsEmpty ||
            natural.Width <= 0d ||
            natural.Height <= 0d)
            return Size.Empty;

        var scale = Math.Min(
            1d,
            Math.Min(requested.Width / natural.Width, requested.Height / natural.Height));
        return new Size(
            Math.Max(1d, Math.Round(natural.Width * scale)),
            Math.Max(1d, Math.Round(natural.Height * scale)));
    }

    private bool IsDisposed
    {
        get
        {
            lock (_sync)
                return _disposed;
        }
    }

    private sealed class WebPFrame(byte[] pngData, TimeSpan delay)
    {
        public byte[] PngData { get; } = pngData;
        public TimeSpan Delay { get; } = delay;
    }
}
