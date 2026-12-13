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

using Microsoft.Win32;
using QuickLook.Common.Annotations;
using QuickLook.Common.ExtensionMethods;
using QuickLook.Common.Helpers;
using QuickLook.Common.Plugin;
using QuickLook.Plugin.ImageViewer.AnimatedImage;
using QuickLook.Plugin.ImageViewer.Helpers;
using QuickLook.Plugin.ImageViewer.NativeMethods;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace QuickLook.Plugin.ImageViewer;

public partial class ImagePanel : UserControl, INotifyPropertyChanged, IDisposable
{
    // Transparent images must reveal the preview window's Acrylic backdrop. The old checkerboard
    // tile painted an opaque image-panel background over it, so even a fully transparent PNG looked
    // like it had a grid behind its pixels.
    private Visibility _backgroundVisibility = Visibility.Collapsed;
    private ContextObject _contextObject;
    private Point? _dragInitPos;
    private Uri _imageSource;
    private bool _isZoomFactorFirstSet = true;
    /// <summary>
    /// v5.6.6: the wheel can magnify up to 8x now. It used to stop at 3x of the *decoded*
    /// pixels - and because a large image is decoded below its real size (see
    /// <c>DecodePixelLimit</c>) and the badge reports the zoom against the file, what the user
    /// saw was lower still (150% for an 8100x8100 photo). 8x is also about the point past
    /// which magnifying a screen-resolution photo stops adding information.
    /// </summary>
    private double _maxZoomFactor = 8d;
    private MetaProvider _meta;
    private readonly LatestPreviewRequest _metadataRequest = new();
    private bool _metadataStarted;
    private double _minZoomFactor = 0.1d;
    private BitmapScalingMode _renderMode = BitmapScalingMode.Linear;
    private bool _showZoomLevelInfo = true;
    private BitmapSource _source;
    private double _zoomFactor = 1d;

    private bool _zoomToFit = true;
    private double _zoomToFitFactor;
    private bool _zoomWithControlKey;

    private Visibility _copyIconVisibility = Visibility.Visible;
    private Visibility _saveAsVisibility = Visibility.Collapsed;
    private Visibility _reverseColorVisibility = Visibility.Collapsed;
    private Visibility _metaIconVisibility = Visibility.Visible;
    private bool _contentReadyFired;
    private DispatcherTimer _readyTimer;
    private DispatcherTimer _zoomChangedTimer;
    private bool _applyingSourceSize;
    private bool _quiesced;
    private bool _useLongImageScrolling;
    private bool _fitViewportUpdatePending;

    /// <summary>
    /// v5.6.6: waits for the zoom to settle before asking for more detail, so a flick of the wheel
    /// does not decode the file once per notch.
    /// </summary>
    private DispatcherTimer _detailTimer;

    public ImagePanel()
    {
        InitializeComponent();

        Resources.MergedDictionaries.Clear();

        buttonCopy.Click += OnCopyOnClick;

        buttonSaveAs.Click += OnSaveAsOnClick;

        buttonReverseColor.Click += OnReverseColorOnClick;

        buttonMeta.Click += (sender, e) => ToggleMetadata();

        buttonBackgroundColour.Click += OnBackgroundColourOnClick;

        SizeChanged += ImagePanel_SizeChanged;
        viewPanelImage.DoZoomToFit += (sender, e) => DoZoomToFit();
        _detailTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(250),
        };
        _detailTimer.Tick += (_, _) =>
        {
            _detailTimer.Stop();
            RequestMoreDetailIfNeeded();
        };
        _zoomChangedTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(500),
        };
        _zoomChangedTimer.Tick += (_, _) =>
        {
            _zoomChangedTimer.Stop();
            if (!_quiesced)
                ZoomChanged?.Invoke(this, EventArgs.Empty);
        };
        viewPanelImage.SourceSizeChanged += OnSourceSizeChanged;
        viewPanelImage.ImageLoaded += (sender, e) =>
        {
            HideImageLoadError();

            if (viewPanelImage.Source is BitmapSource bitmap &&
                (long)bitmap.PixelWidth * bitmap.PixelHeight > LargeImageDecodeGate.ThresholdPixels)
            {
                HadLargeDecode = true;
            }

            // v1.2.14: signal content readiness BEFORE IsBusy flips so the
            // viewer window can swap the pending content in atomically.
            FireContentReady();
            if (ContextObject != null)
                ContextObject.IsBusy = false;

            // v1.2.13: re-fit once layout settles. The zoom-to-fit computed at
            // source-arrival time can run before the panel has its final size
            // (window still resizing on a switch), which would leave the image
            // unfitted with blank space around it.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (ZoomToFit && viewPanel.ActualWidth > 0 && viewPanel.ActualHeight > 0)
                    DoZoomToFit();
            }), DispatcherPriority.Render);
        };
        viewPanelImage.ImageLoadFailed += (_, e) => ShowImageLoadError(e.Exception);

        // v1.2.14: if the first frame never arrives (slow or failed decode),
        // swap the content in after a timeout so the window is not stuck on the
        // previous preview forever.
        _readyTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _readyTimer.Tick += (_, _) =>
        {
            if (viewPanelImage?.Source == null)
                ShowImageLoadError(null, timedOut: true);

            if (FireContentReady() && ContextObject != null)
                ContextObject.IsBusy = false;
        };
        _readyTimer.Start();

        viewPanel.PreviewMouseWheel += ViewPanel_PreviewMouseWheel;
        viewPanel.MouseLeftButtonDown += ViewPanel_MouseLeftButtonDown;
        viewPanel.MouseMove += ViewPanel_MouseMove;
        viewPanel.MouseDoubleClick += ViewPanel_MouseDoubleClick;
        viewPanel.ScrollChanged += (_, e) =>
        {
            if (UseLongImageScrolling && ZoomToFit && !_fitViewportUpdatePending &&
                (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0))
            {
                _fitViewportUpdatePending = true;
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    _fitViewportUpdatePending = false;
                    if (IsLoaded && !_quiesced && ZoomToFit)
                        DoZoomToFit();
                }), DispatcherPriority.Loaded);
            }

            ViewChanged?.Invoke(this, EventArgs.Empty);
        };

        viewPanel.ManipulationInertiaStarting += ViewPanel_ManipulationInertiaStarting;
        viewPanel.ManipulationStarting += ViewPanel_ManipulationStarting;
        viewPanel.ManipulationDelta += ViewPanel_ManipulationDelta;
    }

    internal ImagePanel(ContextObject context, MetaProvider meta) : this()
    {
        ContextObject = context;
        Meta = meta;

        _ = meta.GetSize();


        Theme = ContextObject.Theme;
    }

    public bool ZoomWithControlKey
    {
        get => _zoomWithControlKey;
        set
        {
            _zoomWithControlKey = value;
            OnPropertyChanged();
        }
    }

    public bool ShowZoomLevelInfo
    {
        get => _showZoomLevelInfo;
        set
        {
            if (value == _showZoomLevelInfo) return;
            _showZoomLevelInfo = value;
            OnPropertyChanged();
        }
    }

    public Themes Theme
    {
        get => ContextObject?.Theme ?? Themes.Dark;
        set
        {
            ContextObject.Theme = value;
            OnPropertyChanged();
        }
    }

    public BitmapScalingMode RenderMode
    {
        get => _renderMode;
        set
        {
            _renderMode = value;
            OnPropertyChanged();
        }
    }

    public bool ZoomToFit
    {
        get => _zoomToFit;
        set
        {
            _zoomToFit = value;
            OnPropertyChanged();
        }
    }

    /// <summary>
    /// The image plugin opts into long-image scrolling. PDF pages share this control and keep the
    /// original fully contained fit unless they explicitly enable the mode as well.
    /// </summary>
    public bool UseLongImageScrolling
    {
        get => _useLongImageScrolling;
        set
        {
            if (_useLongImageScrolling == value)
                return;

            _useLongImageScrolling = value;
            UpdateZoomToFitFactor();
        }
    }

    public Visibility CopyIconVisibility
    {
        get => _copyIconVisibility;
        set
        {
            _copyIconVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility SaveAsVisibility
    {
        get => _saveAsVisibility;
        set
        {
            _saveAsVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility ReverseColorVisibility
    {
        get => _reverseColorVisibility;
        set
        {
            _reverseColorVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility MetaIconVisibility
    {
        get => _metaIconVisibility;
        set
        {
            _metaIconVisibility = value;
            OnPropertyChanged();
        }
    }

    public Visibility BackgroundVisibility
    {
        get => _backgroundVisibility;
        set
        {
            _backgroundVisibility = value;
            OnPropertyChanged();
        }
    }

    public double MinZoomFactor
    {
        get => _minZoomFactor;
        set
        {
            _minZoomFactor = value;
            OnPropertyChanged();
        }
    }

    public double MaxZoomFactor
    {
        get => _maxZoomFactor;
        set
        {
            _maxZoomFactor = value;
            OnPropertyChanged();
        }
    }

    public double ZoomToFitFactor
    {
        get => _zoomToFitFactor;
        private set
        {
            _zoomToFitFactor = value;
            OnPropertyChanged();
        }
    }

    public double ZoomFactor
    {
        get => _zoomFactor;
        private set
        {
            _zoomFactor = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(ZoomDisplayFactor));

            if (_isZoomFactorFirstSet)
            {
                _isZoomFactorFirstSet = false;
                return;
            }
        }
    }

    /// <summary>
    /// v5.0.5: what the zoom badge shows. Zoom lives in the decoded bitmap's pixel space, and a
    /// very large image is decoded below its real size (see <c>DecodePixelLimit</c>) - scaling by
    /// decoded/real keeps the badge truthful about the file instead of about the downscaled copy.
    /// </summary>
    public double ZoomDisplayFactor => ZoomFactor * DecodeScale;

    /// <summary>
    /// v6.1.0: true when this preview decoded a bitmap above the large-image threshold. The
    /// plugin uses it to reclaim the managed buffers when the preview closes.
    /// </summary>
    internal bool HadLargeDecode { get; private set; }

    /// <summary>Decoded size / real image size; 1 for an image decoded at full resolution.</summary>
    private double DecodeScale
    {
        get
        {
            var real = _meta?.GetSize() ?? default;
            var source = viewPanelImage?.Source;
            if (source == null || real.Width <= 0 || real.Height <= 0)
                return 1d;

            // v6.1.0: the DPI hack makes Width DIPs, not pixels - use the pixel size so the
            // badge stays truthful at 150%/200% display scaling.
            var scale = source is BitmapSource bitmap
                ? Math.Min(bitmap.PixelWidth / real.Width, bitmap.PixelHeight / real.Height)
                : Math.Min(source.Width / real.Width, source.Height / real.Height);
            return double.IsNaN(scale) || scale <= 0 ? 1d : Math.Min(1d, scale);
        }
    }

    public Uri ImageUriSource
    {
        get => _imageSource;
        set
        {
            _imageSource = value;

            OnPropertyChanged();
        }
    }

    public BitmapSource Source
    {
        get => _source;
        set
        {
            _source = value;
            OnPropertyChanged();

            if (ImageUriSource == null)
                viewPanelImage.Source = _source;
        }
    }

    public ContextObject ContextObject
    {
        get => _contextObject;
        set
        {
            _contextObject = value;
            OnPropertyChanged();
        }
    }

    public MetaProvider Meta
    {
        get => _meta;
        set
        {
            if (Equals(value, _meta)) return;
            _meta = value;
            OnPropertyChanged();
        }
    }

    public void Dispose()
    {
        _quiesced = true;
        _metadataRequest.Invalidate();
        _detailTimer?.Stop();
        _detailTimer = null;
        _zoomChangedTimer?.Stop();
        _zoomChangedTimer = null;
        _readyTimer?.Stop();
        _readyTimer = null;
        viewPanelImage?.Dispose();
        viewPanelImage = null;
    }

    /// <summary>
    /// v6.0.0: the preview is being replaced. Stop work that can still consume CPU and leave the
    /// decoded frame in place for the host's stale-content bridge.
    /// </summary>
    public void Quiesce()
    {
        if (_quiesced)
            return;

        _quiesced = true;
        _metadataRequest.Invalidate();
        _detailTimer?.Stop();
        _zoomChangedTimer?.Stop();
        _readyTimer?.Stop();
        viewPanelImage?.Quiesce();
    }

    public event PropertyChangedEventHandler PropertyChanged;

    private void OnCopyOnClick(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_source is not null)
            {
                ClipboardEx.SetClipboardImage(_source);
                return;
            }

            if (viewPanelImage.Source is BitmapSource bitmapSource)
            {
                ClipboardEx.SetClipboardImage(bitmapSource);
                return;
            }
        }
        catch
        {
            ///
        }
    }

    private void OnSaveAsOnClick(object sender, RoutedEventArgs e)
    {
        if (_source == null)
        {
            return;
        }

        var dialog = new SaveFileDialog()
        {
            Filter = "PNG Image|*.png",
            DefaultExt = ".png",
            FileName = Path.GetFileNameWithoutExtension(ContextObject.Title)
        };

        if (dialog.ShowDialog() == true)
        {
            try
            {
                if (File.Exists(dialog.FileName))
                {
                    File.Delete(dialog.FileName);
                }

                PngBitmapEncoder encoder = new();
                encoder.Frames.Add(BitmapFrame.Create(_source));
                using FileStream stream = new(dialog.FileName, FileMode.Create, FileAccess.Write);
                encoder.Save(stream);
            }
            catch
            {
                ///
            }
        }
    }

    private void OnReverseColorOnClick(object sender, RoutedEventArgs e)
    {
        if (_source == null)
        {
            return;
        }

        Source = _source.InvertColors();
    }

    private void OnBackgroundColourOnClick(object sender, RoutedEventArgs e)
    {
        Theme = Theme == Themes.Dark ? Themes.Light : Themes.Dark;

        SettingHelper.Set("LastTheme", (int)Theme, "QuickLook.Plugin.ImageViewer");
    }

    internal void ToggleMetadata()
    {
        if (_quiesced || Meta == null)
            return;

        textMeta.Visibility = textMeta.Visibility == Visibility.Collapsed
            ? Visibility.Visible
            : Visibility.Collapsed;
        if (_metadataStarted)
            return;

        _metadataStarted = true;
        textMeta.Text = "…";
        _ = LoadMetaAsync(Meta);
    }

    private async Task LoadMetaAsync(MetaProvider meta)
    {
        var request = _metadataRequest.Begin();
        try
        {
            var entries = await Task.Run(() =>
            {
                var values = meta.GetExif().Values;
                request.ThrowIfCancellationRequested();
                return values
                    .Where(m => !string.IsNullOrWhiteSpace(m.Item1) && !string.IsNullOrWhiteSpace(m.Item2))
                    .Select(m => (Label: m.Item1, Value: m.Item2))
                    .ToList();
            }, request);
            if (request.IsCancellationRequested)
                return;
            if (entries.Count == 0)
            {
                ShowMissingMetadata();
                return;
            }

            textMeta.Inlines.Clear();
            foreach (var (label, value) in entries)
            {
                if (textMeta.Inlines.Count > 0)
                    textMeta.Inlines.Add(new LineBreak());
                textMeta.Inlines.Add(new Run(label) { FontWeight = FontWeights.SemiBold });
                textMeta.Inlines.Add(": ");
                textMeta.Inlines.Add(value);
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested) { }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            if (!request.IsCancellationRequested)
                ShowMissingMetadata();
        }
    }

    private void ShowMissingMetadata() => textMeta.Text = GetImageString("Image_NoMetadata", "No image information available");

    public event EventHandler<int> ImageScrolled;

    public event EventHandler ZoomChanged;

    /// <summary>
    /// v6.1.8: fired whenever the visible part of the picture moves or scales.
    /// Unlike <see cref="ZoomChanged"/> this is not debounced, because an
    /// overlay has to follow the picture while the user drags or scrolls it.
    /// </summary>
    public event EventHandler ViewChanged;

    /// <summary>
    /// v1.2.14: fired once when the first image frame is decoded (or after the
    /// readiness timeout), letting the viewer swap this panel in without a
    /// blank loading state.
    /// </summary>
    public event Action ContentReady;

    private bool FireContentReady()
    {
        if (_quiesced)
            return false;

        if (_contentReadyFired)
            return false;

        _contentReadyFired = true;
        _readyTimer?.Stop();
        ContentReady?.Invoke();
        return true;
    }

    private void ShowImageLoadError(Exception exception, bool timedOut = false)
    {
        if (_quiesced || errorPanel == null)
            return;

        var path = _imageSource?.LocalPath;
        var fileName = string.IsNullOrWhiteSpace(path)
            ? Path.GetFileName(ContextObject?.Title)
            : Path.GetFileName(path);

        errorTitle.Text = GetImageString(
            "Image_PreviewFailedTitle", "Image preview failed");
        errorFileName.Text = string.IsNullOrWhiteSpace(fileName) ? "?" : fileName;
        errorReason.Text = timedOut
            ? GetImageString(
                "Image_PreviewFailedTimeout",
                "The image did not finish loading. It may be damaged or unusually large.")
            : GetImageFailureReason(exception);
        errorHint.Text = GetImageString(
            "Image_PreviewFailedHint",
            "Check that the file is complete, or open it in another application. Diagnostic details are available in the log.");

        var detail = exception?.GetBaseException().Message?.Trim();
        if (string.IsNullOrWhiteSpace(detail))
        {
            errorDetail.Text = string.Empty;
            errorDetail.Visibility = Visibility.Collapsed;
        }
        else
        {
            errorDetail.Text = string.Format(
                GetImageString("Image_PreviewFailedDetails", "Details: {0}"),
                detail.Length > 300 ? detail[..300] + "..." : detail);
            errorDetail.Visibility = Visibility.Visible;
        }

        viewPanel.Visibility = Visibility.Collapsed;
        imageActions.Visibility = Visibility.Collapsed;
        textMeta.Visibility = Visibility.Collapsed;
        zoomLevelInfo.Visibility = Visibility.Collapsed;
        errorPanel.Visibility = Visibility.Visible;

        FireContentReady();
        if (ContextObject != null)
            ContextObject.IsBusy = false;
    }

    private void HideImageLoadError()
    {
        if (errorPanel == null || errorPanel.Visibility != Visibility.Visible)
            return;

        errorPanel.Visibility = Visibility.Collapsed;
        viewPanel.Visibility = Visibility.Visible;
        imageActions.Visibility = Visibility.Collapsed;
        textMeta.Visibility = Visibility.Collapsed;
        zoomLevelInfo.Visibility = Visibility.Visible;
    }

    private static string GetImageFailureReason(Exception exception)
    {
        exception = exception?.GetBaseException();

        return exception switch
        {
            UnauthorizedAccessException => GetImageString(
                "Image_PreviewFailedAccess",
                "The file could not be read because access was denied."),
            FileNotFoundException or DirectoryNotFoundException => GetImageString(
                "Image_PreviewFailedMissing",
                "The file could not be found. It may have been moved or deleted."),
            IOException => GetImageString(
                "Image_PreviewFailedRead",
                "The file could not be read. It may be in use, incomplete, or stored on an unavailable device."),
            ImageContainerTruncatedException => GetImageString(
                "Image_PreviewFailedStructure",
                "The image file is incomplete. Its container ends before the expected image data."),
            ImageFileTypeMismatchException => GetImageString(
                "Image_PreviewFailedMismatch",
                "The file content does not match its image extension."),
            ImageContainerMalformedException => GetImageString(
                "Image_PreviewFailedMalformed",
                "The image container is invalid or damaged and cannot be read."),
            InvalidDataException => GetImageString(
                "Image_PreviewFailedStructure",
                "The image file is incomplete. Its container ends before the expected image data."),
            NotSupportedException => GetImageString(
                "Image_PreviewFailedUnsupported",
                "The image format is not supported by the available decoders."),
            _ => GetImageString(
                "Image_PreviewFailedDecode",
                "The decoder could not produce a picture. The file may be damaged, incomplete, or in an unsupported format."),
        };
    }

    private static string GetImageString(string id, string fallback)
        => TranslationHelper.Get(
            id,
            failsafe: fallback,
            domain: "QuickLook.Plugin.ImageViewer");

    private void ImagePanel_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        UpdateZoomToFitFactor();

        if (ZoomToFit)
            DoZoomToFit();

        ViewChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ViewPanel_ManipulationInertiaStarting(object sender, ManipulationInertiaStartingEventArgs e)
    {
        e.TranslationBehavior = new InertiaTranslationBehavior
        {
            InitialVelocity = e.InitialVelocities.LinearVelocity,
            DesiredDeceleration = 10d * 96d / (1000d * 1000d)
        };
    }

    private void ViewPanel_ManipulationStarting(object sender, ManipulationStartingEventArgs e)
    {
        e.ManipulationContainer = viewPanel;
        e.Mode = ManipulationModes.Scale | ManipulationModes.Translate;
    }

    private void ViewPanel_ManipulationDelta(object sender, ManipulationDeltaEventArgs e)
    {
        var delta = e.DeltaManipulation;

        var newZoom = ZoomFactor + ZoomFactor * (delta.Scale.X - 1);

        Zoom(newZoom);

        viewPanel.ScrollToHorizontalOffset(viewPanel.HorizontalOffset - delta.Translation.X);
        viewPanel.ScrollToVerticalOffset(viewPanel.VerticalOffset - delta.Translation.Y);

        e.Handled = true;
    }

    private void ViewPanel_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.MouseDevice.Capture(viewPanel);

        _dragInitPos = e.GetPosition(viewPanel);
        var temp = _dragInitPos.Value; // Point is a type value
        temp.Offset(viewPanel.HorizontalOffset, viewPanel.VerticalOffset);
        _dragInitPos = temp;
    }

    private void ViewPanel_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        DoZoomToFit();
    }

    private void ViewPanel_MouseMove(object sender, MouseEventArgs e)
    {
        if (!_dragInitPos.HasValue)
            return;

        if (e.LeftButton == MouseButtonState.Released)
        {
            e.MouseDevice.Capture(null);

            _dragInitPos = null;
            return;
        }

        e.Handled = true;

        var delta = _dragInitPos.Value - e.GetPosition(viewPanel);

        viewPanel.ScrollToHorizontalOffset(delta.X);
        viewPanel.ScrollToVerticalOffset(delta.Y);
    }

    private void ViewPanel_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;

        var imageSize = viewPanelImage?.Source is { } imageSource
            ? new Size(imageSource.Width, imageSource.Height)
            : Size.Empty;
        var longImage = UseLongImageScrolling && ImageZoom.IsLongImage(imageSize);
        var controlPressed = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        var viewport = new Size(viewPanel.ViewportWidth, viewPanel.ViewportHeight);

        // A long image whose fitted long axis actually overflows opens at a readable scale, so the
        // ordinary wheel is more useful for moving through it. Ultra-thin strips can fit completely
        // after the responsive window sizing, where consuming the wheel for a no-op scroll would
        // stop zooming entirely. Ctrl+wheel always zooms.
        if (longImage && !controlPressed &&
            ImageZoom.HasLongAxisOverflow(viewport, imageSize, ZoomFactor))
        {
            ScrollImageByWheel(e.Delta, imageSize.Width > imageSize.Height);
            return;
        }

        // normal scroll when Control is not pressed, useful for PdfViewer
        if (ZoomWithControlKey && !controlPressed)
        {
            viewPanel.ScrollToVerticalOffset(viewPanel.VerticalOffset - e.Delta);
            ImageScrolled?.Invoke(this, e.Delta);
            return;
        }

        // otherwise, perform normal zooming: a relative step, so one notch is the same change
        // at 10% and at 800%, and fractional deltas (high-resolution wheels, touchpads) count.
        var newZoom = ImageZoom.Step(ZoomFactor, e.Delta / 120d);

        Zoom(newZoom);
    }

    private void ScrollImageByWheel(int delta, bool horizontalImage)
    {
        var horizontal = horizontalImage ||
                         (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

        if (horizontal && viewPanel.ScrollableWidth > 0d)
            viewPanel.ScrollToHorizontalOffset(viewPanel.HorizontalOffset - delta);
        else
            viewPanel.ScrollToVerticalOffset(viewPanel.VerticalOffset - delta);

        ImageScrolled?.Invoke(this, delta);
    }

    public Size GetScrollSize()
    {
        return new Size(viewPanel.ScrollableWidth, viewPanel.ScrollableHeight);
    }

    public Point GetScrollPosition()
    {
        return new Point(viewPanel.HorizontalOffset, viewPanel.VerticalOffset);
    }

    public void SetScrollPosition(Point point)
    {
        viewPanel.ScrollToHorizontalOffset(point.X);
        viewPanel.ScrollToVerticalOffset(point.Y);
    }

    /// <summary>
    /// v6.1.8: the visible part of the displayed bitmap, in the bitmap's own
    /// DIP space. The PDF viewer uses it to paint a sharper tile over a page
    /// whose full-page raster had to be capped.
    /// </summary>
    public Rect GetVisibleSourceRect()
    {
        var source = viewPanelImage?.Source;
        var zoom = ZoomFactor;

        if (source is null || viewPanel.ViewportWidth <= 0 || viewPanel.ViewportHeight <= 0 ||
            zoom <= 0d || double.IsNaN(zoom))
            return Rect.Empty;

        var origin = viewPanelImage.TranslatePoint(new Point(0, 0), viewPanel);
        var image = new Rect(origin, new Size(source.Width * zoom, source.Height * zoom));
        var visible = Rect.Intersect(
            image, new Rect(0, 0, viewPanel.ViewportWidth, viewPanel.ViewportHeight));

        if (visible.IsEmpty || visible.Width <= 0d || visible.Height <= 0d)
            return Rect.Empty;

        return new Rect(
            (visible.X - origin.X) / zoom,
            (visible.Y - origin.Y) / zoom,
            visible.Width / zoom,
            visible.Height / zoom);
    }

    /// <summary>The bitmap's top-left corner in viewport DIPs.</summary>
    public Point GetSourceOrigin()
    {
        if (viewPanelImage?.Source is null)
            return new Point();

        return viewPanelImage.TranslatePoint(new Point(0, 0), viewPanel);
    }

    /// <summary>The area the scrollbars leave for the picture, in DIPs.</summary>
    public Size GetViewportSize()
        => new(viewPanel.ViewportWidth, viewPanel.ViewportHeight);

    public void DoZoomToFit()
    {
        if (viewPanel.ActualWidth <= 0 || viewPanel.ActualHeight <= 0)
            return;

        UpdateZoomToFitFactor();

        Zoom(ZoomToFitFactor, false, true);
    }

    /// <summary>
    /// Fits explicitly measured content to the scroll viewer's current viewport. The PDF viewer uses
    /// this after the host has resized and laid out the page: its image source can still reflect the
    /// previous viewport for one layout pass, which made an A2 page fit the full window and then be
    /// clipped by the thumbnail column.
    /// </summary>
    public void DoZoomToFitToViewport()
    {
        if (viewPanelImage?.Source is not { } source ||
            source.Width <= 0d || source.Height <= 0d)
            return;

        var viewport = GetViewportSize();
        if (viewport.Width <= 0d || viewport.Height <= 0d)
            viewport = new Size(viewPanel.ActualWidth, viewPanel.ActualHeight);
        if (viewport.Width <= 0d || viewport.Height <= 0d)
            return;

        var contentSize = new Size(source.Width, source.Height);
        ZoomToFitFactor = UseLongImageScrolling
            ? ImageZoom.ImageFitFactor(viewport, contentSize)
            : ImageZoom.FitFactor(viewport, contentSize);
        Zoom(ZoomToFitFactor, false, true);
    }

    /// <summary>
    /// v6.1.2: lets the PDF viewer ask the exact question the fit zoom asks, so
    /// its bitmap is rendered for the same viewport the image will be fitted to.
    /// </summary>
    public double GetZoomToFitFactor(Size contentSize)
        => ImageZoom.FitFactor(GetFitViewport(), contentSize);

    private void UpdateZoomToFitFactor()
    {
        if (viewPanelImage?.Source == null)
        {
            ZoomToFitFactor = 1d;
            return;
        }

        if (viewPanel.ActualWidth <= 0 || viewPanel.ActualHeight <= 0)
            return; // layout not ready yet; SizeChanged will re-run this

        var viewport = GetFitViewport();

        ZoomToFitFactor = UseLongImageScrolling
            ? ImageZoom.ImageFitFactor(
                viewport,
                new Size(viewPanelImage.Source.Width, viewPanelImage.Source.Height))
            : ImageZoom.FitFactor(
                viewport,
                new Size(viewPanelImage.Source.Width, viewPanelImage.Source.Height));
    }

    /// <summary>
    /// The scroll viewer's content area excludes its scrollbars and is the only region a fitted
    /// page can occupy without being clipped. ActualWidth can still describe the pre-scrollbar
    /// layout during the first PDF pass, so prefer the realised viewport.
    /// </summary>
    private Size GetFitViewport()
    {
        var width = viewPanel.ViewportWidth > 0d && !double.IsNaN(viewPanel.ViewportWidth)
            ? viewPanel.ViewportWidth
            : viewPanel.ActualWidth;
        var height = viewPanel.ViewportHeight > 0d && !double.IsNaN(viewPanel.ViewportHeight)
            ? viewPanel.ViewportHeight
            : viewPanel.ActualHeight;
        return new Size(width, height);
    }

    public void ResetZoom()
    {
        ZoomToFitFactor = 1;
        Zoom(1d, true, ZoomToFit);
    }

    public void Zoom(double factor, bool suppressEvent = false, bool isToFit = false)
    {
        // A nonsense factor (a driver sending a NaN delta, say) must not reach the ScaleTransform:
        // a NaN scale makes the image disappear and every later zoom stay broken.
        if (viewPanelImage?.Source == null || double.IsNaN(factor))
            return;

        // v5.6.6: the two landmarks - fit-to-window and 1:1 - used to snap the factor straight
        // onto them, so a single wheel notch could jump several times: from a large image whose
        // fit factor is 0.3 the first notch went all the way to 100%, while a small image that
        // already sits near 1:1 barely moved. That is why zooming felt different from picture to
        // picture. A notch now steps towards a landmark and lands on it only when it was heading
        // there anyway, which keeps 100% and "exactly fit" reachable without the jump.
        if (!isToFit)
        {
            factor = ImageZoom.LandOnLandmark(ZoomFactor, factor, ZoomToFitFactor);

            // Translate 100% in the original file into the decoded bitmap's coordinate space.
            var oneToOne = DecodeScale > 0 ? 1d / DecodeScale : 1d;
            factor = ImageZoom.LandOnLandmark(ZoomFactor, factor, oneToOne);
        }

        factor = ImageZoom.LimitZoom(
            factor, MinZoomFactor, EffectiveMaxZoomFactor, ZoomToFitFactor);

        ZoomFactor = factor;
        ZoomToFit = isToFit || Math.Abs(factor - ZoomToFitFactor) < 0.001d;

        // v5.6.6: magnifying past the detail that was decoded asks the file again (debounced).
        _detailTimer?.Stop();
        _detailTimer?.Start();

        // v1.2.14: only show the zoom percentage badge for manual zooming
        // (wheel/pinch); automatic fit-to-window during previews/switches
        // should not flash a percentage overlay.
        if (ShowZoomLevelInfo && !isToFit && !suppressEvent)
            ((Storyboard)zoomLevelInfo.FindResource("StoryboardShowZoomLevelInfo")).Begin();

        var sourceSize = new Size(viewPanelImage.Source.Width, viewPanelImage.Source.Height);
        var position = ZoomToFit
            ? new Point(sourceSize.Width / 2, sourceSize.Height / 2)
            : Mouse.GetPosition(viewPanelImage);

        viewPanelImage.LayoutTransform = new ScaleTransform(factor, factor);

        viewPanel.InvalidateMeasure();

        // critical for calculating offset
        viewPanel.ScrollToHorizontalOffset(0);
        viewPanel.ScrollToVerticalOffset(0);
        UpdateLayout();

        var offset = ZoomToFit && UseLongImageScrolling && ImageZoom.IsLongImage(sourceSize)
            ? new Vector(viewPanel.ScrollableWidth / 2, viewPanel.ScrollableHeight / 2)
            : viewPanelImage.TranslatePoint(position, viewPanel) - Mouse.GetPosition(viewPanel);
        viewPanel.ScrollToHorizontalOffset(offset.X);
        viewPanel.ScrollToVerticalOffset(offset.Y);
        UpdateLayout();

        ViewChanged?.Invoke(this, EventArgs.Empty);

        if (!suppressEvent)
            FireZoomChangedEvent();
    }

    /// <summary>
    /// v5.6.6: the zoom has settled - if it is magnifying pixels that were never decoded, decode
    /// the file again at the size being looked at. The placeholder is scaled to the same capped
    /// target either way, so the geometry (zoom, fit, scroll) is untouched and only the detail
    /// changes; the file's own size is the ceiling, because no decode can add detail that is not
    /// in the file.
    /// </summary>
    private void RequestMoreDetailIfNeeded()
    {
        var real = _meta?.GetSize() ?? default;
        if (viewPanelImage?.Source == null || real.IsEmpty)
            return;

        if (_applyingSourceSize)
            return;

        var dpi = VisualTreeHelper.GetDpi(this);

        var needed = ImageZoom.NeededDetailSizeForSource(
            new Size(viewPanelImage.Source.Width, viewPanelImage.Source.Height),
            ZoomFactor, dpi.DpiScaleX, dpi.DpiScaleY, real);

        if (needed is not { } size)
            return;

        if ((long)size.Width * (long)size.Height > LargeImageDecodeGate.ThresholdPixels)
            HadLargeDecode = true;

        // Rare enough to be worth a line: it is the difference between a soft and a sharp
        // magnification, and the only way to tell from a bug report whether it happened.
        ProcessHelper.WriteLog(
            $"Image detail decode: {size.Width:F0}x{size.Height:F0} at zoom {ZoomFactor:F2}");
        viewPanelImage.ReloadAt(size);
    }

    /// <summary>
    /// v6.1.0: a detail decode replaced the bitmap with one decoded at another size. Keep the
    /// visible size and scroll position by converting the zoom into the new bitmap's coordinate
    /// space. The layout is source * zoom, so old * oldZoom == new * newZoom.
    /// </summary>
    private void OnSourceSizeChanged(object sender, SourceSizeChangedEventArgs e)
    {
        if (_applyingSourceSize || e.OldSize.IsEmpty || e.NewSize.IsEmpty)
            return;

        // The first frame has not been fitted yet; ImageLoaded will do it with the final size.
        if (!_contentReadyFired)
            return;

        if (viewPanelImage.Source is BitmapSource bitmap &&
            (long)bitmap.PixelWidth * bitmap.PixelHeight > LargeImageDecodeGate.ThresholdPixels)
        {
            HadLargeDecode = true;
        }

        var wasFit = ZoomToFit;
        var newZoom = ImageZoom.ZoomAfterSourceChange(ZoomFactor, e.OldSize, e.NewSize);
        if (newZoom <= 0 || double.IsNaN(newZoom))
            return;

        _applyingSourceSize = true;
        try
        {
            var horizontal = viewPanel.HorizontalOffset;
            var vertical = viewPanel.VerticalOffset;

            ZoomFactor = newZoom;
            UpdateZoomToFitFactor();
            ZoomToFit = wasFit || Math.Abs(newZoom - ZoomToFitFactor) < 0.001d;
            viewPanelImage.LayoutTransform = new ScaleTransform(newZoom, newZoom);
            viewPanel.InvalidateMeasure();
            UpdateLayout();

            viewPanel.ScrollToHorizontalOffset(horizontal);
            viewPanel.ScrollToVerticalOffset(vertical);
        }
        finally
        {
            _applyingSourceSize = false;
        }

        // The window may still be settling after the first frame was swapped in. Re-run the
        // normal fit once layout has caught up, without leaving the enlarged intermediate frame
        // visible first.
        if (wasFit)
            Dispatcher.BeginInvoke(new Action(DoZoomToFit), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// v6.1.0: the file can be magnified up to 8x of the capped decode, as before. The bitmap's
    /// own coordinate space is smaller than that cap until the detail decode arrives, so the
    /// zoom cap has to grow by the same ratio - otherwise a thumbnail could never reach 100%.
    /// </summary>
    private double EffectiveMaxZoomFactor
    {
        get
        {
            var real = _meta?.GetSize() ?? default;
            if (real.IsEmpty || real.Width <= 0 || real.Height <= 0)
                return MaxZoomFactor;

            var capped = DecodePixelLimit.Limit(real);
            var cappedScale = Math.Min(capped.Width / real.Width, capped.Height / real.Height);

            return cappedScale <= 0 || double.IsNaN(cappedScale)
                ? MaxZoomFactor
                : MaxZoomFactor / Math.Max(0.05d, cappedScale);
        }
    }

    private void FireZoomChangedEvent()
    {
        if (_quiesced || _zoomChangedTimer == null)
            return;

        _zoomChangedTimer.Stop();
        _zoomChangedTimer.Start();
    }

    [NotifyPropertyChangedInvocator]
    protected virtual void OnPropertyChanged([CallerMemberName] string propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    public void ScrollToTop()
    {
        viewPanel.ScrollToTop();
    }

    public void ScrollToBottom()
    {
        viewPanel.ScrollToBottom();
    }
}
