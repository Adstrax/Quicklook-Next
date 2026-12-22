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
using QuickLook.Common.Plugin.MoreMenu;
using QuickLook.Plugin.ImageViewer.AnimatedImage.Providers;
using QuickLook.Plugin.ImageViewer.Helpers;
using QuickLook.Plugin.ImageViewer.Webview;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using ImageMagick;

namespace QuickLook.Plugin.ImageViewer;

public sealed partial class Plugin : IViewer, IMoreMenu, IPreviewQuiesce, IPreShowLayout
{
    bool IPreShowLayout.NeedsMonitorColorProfile =>
        SettingHelper.Get("UseColorProfile", false, "QuickLook.Plugin.ImageViewer");

    private static readonly HashSet<string> WellKnownExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".apng", ".ari", ".arw", ".avif", ".ani",
        ".bay", ".bmp",
        ".cap", ".cr2", ".cr3", ".crw", ".cur", ".clip",
        ".dcr", ".dcs", ".dds", ".dng", ".drf", ".dcm", ".dicom",
        ".eip", ".emf", ".erf", ".exr", ".excalidraw",
        ".fff",
        ".gfie", ".gfi", ".gif",
        ".hdr", ".heic", ".heif",
        ".ico", ".icon", ".icns", ".iiq",
        ".jfif", ".jp2", ".jpeg", ".jpg", ".jxl", ".j2k", ".jpf", ".jpx", ".jpm", ".jxr",
        ".k25", ".kdc",
        ".mdc", ".mef", ".mos", ".mrw", ".mj2", ".miff",
        ".nef", ".nrw",
        ".obm", ".orf",
        ".pbm", ".pcx", ".pef", ".pgm", ".png", ".pnm", ".ppm", ".psb", ".psd", ".ptx", ".pxn",
        ".qoi",
        ".r3d", ".raf", ".raw", ".rw2", ".rwl", ".rwz",
        ".sr2", ".srf", ".srw", ".svg", ".svgz",
        ".tga", ".tif", ".tiff",
        ".wdp", ".webp", ".wmf",
        ".x3f", ".xcf", ".xbm", ".xpm",
    };

    private ImagePanel _ip;
    private string _currentPath;
    private MetaProvider _meta;
    private bool _active;
    // v5.0.5: set when the current image is decoded below its real size (see DecodePixelLimit);
    // used to say so in the title and to collect the big buffers when the preview closes.
    private bool _decodeLimited;

    private IWebImagePanel _ipWeb;
    private IWebMetaProvider _metaWeb;

    public int Priority => 0;

    public IEnumerable<IMenuItem> MenuItems => GetMenuItems();

    public void Init()
    {
        // Option of UseColorProfile:
        // Default is False (disable color profile conversion)
        // Note that enabling this feature will slow down image previewing, especially on large images.
        var useColorProfile = SettingHelper.Get("UseColorProfile", false, "QuickLook.Plugin.ImageViewer");

        // Option of UseNativeProvider:
        // Default is True (disable precise colors and choose faster response)
        // Note that disabling this feature may slightly slow down image previewing but you can get precise colors.
        var useNativeProvider = SettingHelper.Get("UseNativeProvider", true, "QuickLook.Plugin.ImageViewer");

        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>(
                useColorProfile ? [".apng"] : [".apng", ".png"],
                typeof(APngProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".gif"],
                typeof(GifProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>(
                useColorProfile ? [] : (useNativeProvider ? [".bmp", ".jpg", ".jpeg", ".jfif", ".tif", ".tiff"] : []),
                typeof(NativeProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".jxr"],
                typeof(WmpProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".icns"],
                typeof(IcnsProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".gfie", ".gfi"],
                typeof(GfieProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".webp"],
                typeof(WebPProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".clip"],
                typeof(ClipProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".cur", ".ani"],
                typeof(CursorProvider)));
#if USESVGSKIA
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".svg"],
                typeof(SvgProvider)));
#endif
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>([".dcm", ".dicom"],
                typeof(DicomProvider)));
        AnimatedImage.AnimatedImage.Providers.Add(
            new KeyValuePair<string[], Type>(["*"],
                typeof(ImageMagickProvider)));

        // v1.2.38: warm up the image decode pipeline (WPF/WIC + ImageMagick
        // native) in the background during startup, so the first image preview
        // does not pay the one-time decoder initialization - which is what
        // shows a gray flash before the first frame on the very first preview.
        _ = Task.Run(WarmUpDecoders);
    }

    private static void WarmUpDecoders()
    {
        try
        {
            // Decode a 1x1 PNG through the same WPF/WIC path used by
            // APngProvider / NativeProvider.
            var png = Convert.FromBase64String(
                "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");
            using var ms = new MemoryStream(png);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
        }
        catch
        {
            // Warm-up is best-effort; never break startup.
        }

        // v3.3.0: the ImageMagick native library (~24 MB) is deliberately NOT
        // pre-loaded at startup anymore. Most previews (png/jpg/gif/bmp/webp)
        // go through WPF/WIC above, and keeping Magick.Native resident in the
        // tray process for every user costs ~24 MB of RAM. The native library
        // still loads lazily the first time an exotic format actually needs it.
    }

    public bool CanHandle(string path)
    {
        if (WebHandler.TryCanHandle(path))
            return true;

        if (Directory.Exists(path))
            return false;

        if (AmbiguousExtensionHelper.IsAmbiguousExtension(path))
            return AmbiguousExtensionHelper.GetRoute(path) == AmbiguousExtensionHelper.Route.Image;

        // Disabled due mishandling text file types e.g., "*.config".
        // Only check extension for well known image and animated image types.
        if (WellKnownExtensions.Contains(Path.GetExtension(path)))
            return true;

        // For files without extensions, check magic numbers for common image formats
        if (!Path.HasExtension(path))
        {
            return IsImageByMagicNumber(path);
        }

        return false;
    }

    private static bool IsImageByMagicNumber(string path)
    {
        try
        {
            if (!File.Exists(path))
                return false;

            ReadOnlySpan<byte> pngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
            ReadOnlySpan<byte> jpegSignature = [0xFF, 0xD8, 0xFF];
            ReadOnlySpan<byte> gif87Signature = [0x47, 0x49, 0x46, 0x38, 0x37, 0x61];
            ReadOnlySpan<byte> gif89Signature = [0x47, 0x49, 0x46, 0x38, 0x39, 0x61];
            ReadOnlySpan<byte> bmpSignature = [0x42, 0x4D];
            ReadOnlySpan<byte> webpRiffSignature = [0x52, 0x49, 0x46, 0x46];
            ReadOnlySpan<byte> webpWebpSignature = [0x57, 0x45, 0x42, 0x50];

            const int maxSignatureLength = 12;

            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length < bmpSignature.Length)
                return false;

            var buffer = new byte[maxSignatureLength];
            var bytesRead = fs.Read(buffer, 0, buffer.Length);
            if (bytesRead < bmpSignature.Length)
                return false;

            // PNG: 89 50 4E 47 0D 0A 1A 0A
            if (bytesRead >= pngSignature.Length &&
                 buffer.AsSpan(0, pngSignature.Length).SequenceEqual(pngSignature))
            {
                return true;
            }

            // JPEG: FF D8 FF
            if (bytesRead >= jpegSignature.Length &&
                buffer.AsSpan(0, jpegSignature.Length).SequenceEqual(jpegSignature))
            {
                return true;
            }

            // GIF: GIF87a or GIF89a
            if (bytesRead >= gif87Signature.Length &&
                (buffer.AsSpan(0, gif87Signature.Length).SequenceEqual(gif87Signature) ||
                 buffer.AsSpan(0, gif89Signature.Length).SequenceEqual(gif89Signature)))
            {
                return true;
            }

            // BMP: BM
            if (bytesRead >= bmpSignature.Length &&
                buffer.AsSpan(0, bmpSignature.Length).SequenceEqual(bmpSignature))
            {
                return true;
            }

            // WebP: RIFF....WEBP
            if (bytesRead >= 12 &&
                buffer.AsSpan(0, webpRiffSignature.Length).SequenceEqual(webpRiffSignature) &&
                buffer.AsSpan(8, webpWebpSignature.Length).SequenceEqual(webpWebpSignature))
            {
                return true;
            }

            return false;
        }
        catch (IOException ex)
        {
            ProcessHelper.WriteLog($"IO error while checking image magic number for {path}: {ex.Message}");
            return false;
        }
        catch (UnauthorizedAccessException ex)
        {
            ProcessHelper.WriteLog($"Access denied while checking image magic number for {path}: {ex.Message}");
            return false;
        }
        catch (Exception ex)
        {
            ProcessHelper.WriteLog($"Unexpected error while checking image magic number for {path}: {ex}");
            return false;
        }
    }

    public void Prepare(string path, ContextObject context)
    {
        context.CenterPreviewOnMonitor = true;
        if (WebHandler.TryPrepare(path, context, out _metaWeb))
            return;

        _meta = new MetaProvider(path);

        // v1.2.29: the image panel shows its own background while the first
        // frame decodes, so the busy spinner is unnecessary for images.
        context.ShowBusyIndicator = false;

        var size = _meta.GetSize();

        // v1.2.14: the first frame is decoded before the content is swapped in
        // (and the window resized), so switching never shows gray letterbox
        // bands from an early resize to the new aspect ratio.
        context.DeferResizeUntilReady = true;

        if (!size.IsEmpty)
        {
            if (ImageZoom.IsLongImage(size))
                context.SetPreferredLongImageSizeFit(size, 0.8d);
            else
            {
                context.FitMinimumWindowToContent = true;
                context.SetPreferredSizeFit(ImageZoom.EnlargeSmallPreview(size), 0.8d);
            }
        }
        else
            context.PreferredSize = ContextObject.DefaultPreviewSize;

        context.Theme = (Themes)SettingHelper.Get("LastTheme", 1, "QuickLook.Plugin.ImageViewer");

        // v1.1.2: auto-hide the top toolbar. The image content now extends under
        // the caption strip (Overlap), so when the toolbar fades out the strip
        // reveals the image instead of the (dark) Mica backdrop — no black frame.
        // Blur/colour/noise stay disabled: the toolbar itself is transparent.
        context.TitlebarAutoHide = true;
        context.TitlebarBlurVisibility = false;
        context.TitlebarColourVisibility = false;
        context.TitlebarOverlap = true;
    }

    public void View(string path, ContextObject context)
    {
        _currentPath = path;
        _active = true;

        if (WebHandler.TryView(path, context, _metaWeb, out _ipWeb))
            return;

        _ip = new ImagePanel(context, _meta);
        _ip.UseLongImageScrolling = true;
        var size = _meta.GetSize();

        // v1.2.14: don't swap the content in until the first frame is decoded;
        // the viewer window applies PendingViewerContent when IsBusy turns
        // false, so switching keeps the previous image on screen with no blank
        // gray flash.
        _ip.ContentReady += () =>
        {
            if (_active)
                context.PendingViewerContent = _ip;
        };

        // v5.0.5: a very large image is decoded below its real size (see DecodePixelLimit) -
        // say so in the title instead of letting the user wonder why zooming past a point
        // stops adding detail. The file's real pixel size stays in the title either way.
        _decodeLimited = !size.IsEmpty && DecodePixelLimit.IsLimited(size);
        var limitHint = _decodeLimited
            ? " · " + string.Format(
                TranslationHelper.Get("Image_PreviewLimited",
                    failsafe: "scaled preview (limit {0} MP)",
                    domain: "QuickLook.Plugin.ImageViewer"),
                DecodePixelLimit.MaxPixels / 1_000_000)
            : string.Empty;

        context.Title = size.IsEmpty
            ? $"{Path.GetFileName(path)}"
            : $"{size.Width}×{size.Height}: {Path.GetFileName(path)}{limitHint}";

        _ip.ImageUriSource = ImageHelper.FilePathToFileUrl(path);

        // Load the custom cursor into the preview panel
        if (new[] { ".cur", ".ani" }.Any(ext => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase)))
        {
            _ip.Cursor = CursorProvider.GetCursor(path) ?? Cursors.Arrow;
        }
    }

    private static long _nextLargeCollection;

    public void Cleanup()
    {
        GC.SuppressFinalize(this);
        _active = false;

        // v6.1.0: the on-demand detail decode can allocate a large frame even when the file is
        // below the 40 MP cap, so the panel reports whether it actually did.
        var hadLargeDecode = _decodeLimited || (_ip?.HadLargeDecode ?? false);

        _ip?.Dispose();
        _ip = null;

        _ipWeb?.Dispose();
        _ipWeb = null;

        // A burst of large files can otherwise request a gen-2 collection
        // at every frame swap. Allow one request per burst, sooner under pressure.
        if (hadLargeDecode)
        {
            _decodeLimited = false;
            var now = Environment.TickCount64;
            var next = System.Threading.Volatile.Read(ref _nextLargeCollection);
            if (now >= next && System.Threading.Interlocked.CompareExchange(ref _nextLargeCollection,
                    now + (PreviewCaches.IsUnderPressure ? 500 : 3000), next) == next)
                GC.Collect(2, GCCollectionMode.Default, blocking: false, compacting: false);
        }
    }

    public void Quiesce()
    {
        _active = false;
        _ip?.Quiesce();
        _ipWeb?.Quiesce();
    }
}
