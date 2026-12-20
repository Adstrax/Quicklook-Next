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

using QuickLook.Common.ExtensionMethods;
using QuickLook.Common.Helpers;
using QuickLook.Common.NativeMethods;
using QuickLook.Common.Plugin;
using QuickLookNext.Helpers;
using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using System.Windows.Threading;
using Wpf.Ui.Violeta.Controls;
using static QuickLook.Common.NativeMethods.Dwmapi;
using Brush = System.Windows.Media.Brush;
using Color = System.Windows.Media.Color;
using FontFamily = System.Windows.Media.FontFamily;
using Size = System.Windows.Size;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace QuickLookNext;

public partial class ViewerWindow : Window
{
    private const double AcrylicTintOpacity = 0.3d;

    private Size _customWindowSize = Size.Empty;
    private readonly Size _defaultMinimumSize;
    private bool _userResizing;
    private string _path = string.Empty;
    private readonly PreviewShowGate _showGate = new();
    private readonly PreviewQuiesceGate _quiesceGate = new();
    private readonly PreviewContextLease _contextLease;
    private FileSystemWatcher _autoReloadWatcher;
    private readonly bool _autoReload;
    private int _lastCursorX;
    private int _lastCursorY;
    private bool _hasLastCursor;
    // ToBitmapSource freezes its result. Reuse it across window rebuilds.
    private static ImageSource _sharedIcon;
    private bool _warmShown;
    // The warm window is already loaded off-screen. Keep it there until the first preview has
    // either measured its content or crossed the progress threshold, instead of briefly showing
    // the placeholder 800x600 surface and then resizing it to the final file.
    private bool _warmWindowAwaitingReveal;
    // v1.3.1: the window is created as a layered window when the user's
    // backdrop is an acrylic material on Win11, so the WCA acrylic renders
    // from the very first frame (see ShouldUseLayeredAcrylic).
    private readonly bool _layeredAcrylic;
    // v1.3.6: polls the cursor while the preview is open so the top bar can be
    // revealed when the cursor enters the top caption zone (the zone is the
    // draggable WindowChrome region, so WPF gets no MouseMove there and a
    // low-level hook turned out unreliable in this app).
    private DispatcherTimer _topBarPollTimer;

    // v5.4.0: whether the bar is *meant* to be visible. The poll re-showed it as soon as the
    // auto-hide began, so a cursor parked on the bar faded it out and back in forever; with the
    // new scrim that loop became obvious. The intended state is tracked here instead, and the
    // bar is hidden only once the cursor has left the top zone.
    private bool _topBarShown;
    private DispatcherTimer _topBarHideTimer;
    private readonly DispatcherTimer _busyIndicatorDelayTimer;
    // v1.3.5: last WCA acrylic result, reported by DiagnoseBackdrop so the
    // smoke tests can assert the acrylic call really succeeded.
    private bool _lastAcrylicOk;

    // v6.0.0: re-applying the backdrop rebuilds the DWM/WCA surface. Doing that on every
    // preview switch flashed through the transparent pages (Markdown especially), so an
    // unchanged backdrop is applied only once.
    private string _lastBackgroundKey;
    private HwndSource _hwndSource;

    /// <summary>
    /// v6.1.1: WPF exposes no IsClosed. The manager keeps the closed instance for one
    /// Background turn (see ViewWindowManager), so it needs a way to tell it apart.
    /// </summary>
    internal bool IsClosedWindow { get; private set; }

    internal ViewerWindow()
    {
        // v1.3.1: Win11's DWM SystembackdropType.Acrylic renders a solid tint
        // on inactive windows and the preview window never activates
        // (ShowActivated=false), so the chosen acrylic only appeared after a
        // click. A layered window + WCA acrylic (the tray-menu recipe) blurs
        // regardless of the activation state.
        _layeredAcrylic = ShouldUseLayeredAcrylic();
        if (_layeredAcrylic)
        {
            // WPF rule: layered windows must not use a native window style.
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            // v1.3.2: the 1px Window border (BorderBrush = dark caption color)
            // would render as a black outline around the layered window.
            BorderThickness = new Thickness(0);
        }

        // this object should be initialized before loading UI components, because many of which are binding to it.
        _contextLease = new PreviewContextLease(
            this, ContextObject_PropertyChanged, ApplyResizeRequest);
        ContextObject = _contextLease.Initialize(Themes.None);
        App.RecordStartupPhase("viewer-ctor-context");

        InitializeComponent();
        _defaultMinimumSize = new Size(MinWidth, MinHeight);
        App.RecordStartupPhase("viewer-ctor-xaml");

        _busyIndicatorDelayTimer = new DispatcherTimer(
            DispatcherPriority.Background,
            Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(BusyIndicatorPolicy.DelayMilliseconds),
        };
        _busyIndicatorDelayTimer.Tick += OnBusyIndicatorDelayElapsed;

        // v1.2.1: start with the user's saved light/dark choice (None = follow system).
        ContextObject.Theme = (Themes)SettingHelper.Get(
            "LastTheme", (int)Themes.None, "QuickLookNext");

        _autoReload = SettingHelper.Get("AutoReload", false);

        Icon = _sharedIcon ??= (App.IsWin10 ? Properties.Resources.app_white_png : Properties.Resources.app_png).ToBitmapSource();
        App.RecordStartupPhase("viewer-ctor-icon");

        FontFamily = new FontFamily(TranslationHelper.Get("UI_FontFamily", failsafe: "Segoe UI"));

        SizeChanged += (_, _) => ApplyLayeredWindowRegion();
        StateChanged += (_, _) => ApplyLayeredWindowRegion();

        windowFrameContainer.PreviewMouseMove += ShowWindowCaptionContainer;

        Topmost = SettingHelper.Get("Topmost", false);
        buttonTop.Tag = Topmost ? "Top" : "Auto";
        buttonTheme.Click += ToggleTheme;

        ShowInTaskbar = SettingHelper.Get("ShowInTaskbar", false);

        Deactivated += (_, _) =>
        {
            if (!SettingHelper.Get("CloseOnLostFocus", false))
                return;
            if (Pinned)
                return;
            if (HasVisibleOwnedWindow())
                return;
            // Defer close to ContextIdle so pending Render/Input operations
            // (e.g. MoveWindow, BringToFront) complete before the window is closed.
            Dispatcher.BeginInvoke(() =>
            {
                if (IsVisible && !Pinned)
                    Close();
            }, DispatcherPriority.ContextIdle);
        };

        Closed += (_, _) =>
        {
            // v6.1.1: WPF has no IsClosed, but the manager now keeps the closed
            // instance until its Background rebuild, and must not Show it again.
            IsClosedWindow = true;
            if (_previewLease)
            {
                _previewLease = false;
                _ = Helpers.PreviewIdle.Shared.ReleaseWhenIdleAsync(Dispatcher);
            }
            _contentPlugin = null;
            _staleViewerContent = null;
            ContextObject.PendingViewerContent = null;
            ContextObject.ViewerContent = null;
            _hwndSource?.RemoveHook(WindowProcedure);
            _hwndSource = null;
            StopTopBarPolling();
            StopTopBarHideWatch();
            StopBusyIndicatorDelay();
            _busyIndicatorDelayTimer.Tick -= OnBusyIndicatorDelayElapsed;
        };

        buttonTop.Click += (_, _) =>
        {
            Topmost = !Topmost;
            SettingHelper.Set("Topmost", Topmost);
            buttonTop.Tag = Topmost ? "Top" : "Auto";
        };

        buttonPin.Click += (_, _) =>
        {
            if (SettingHelper.Get("CloseOnLostFocus", false))
            {
                Pinned = !Pinned;
                ViewWindowManager.GetInstance().ForgetCurrentWindow();
                return;
            }

            if (Pinned)
            {
                Toast.Information(TranslationHelper.Get("InfoPanel_CantPreventClosing"));
                return;
            }

            ViewWindowManager.GetInstance().ForgetCurrentWindow();
        };

        buttonCloseWindow.Click += (_, _) =>
        {
            Close();
        };

        buttonOpen.ToolTipOpening += (_, _) =>
        {
            if (!string.IsNullOrEmpty(_path))
                SetOpenWithButtonAndPath();
        };

        buttonOpen.Click += (_, _) =>
        {
            if (Pinned)
                RunAndClose();
            else
                ViewWindowManager.GetInstance().RunAndClosePreview();
        };

        buttonReload.Click += (_, _) =>
        {
            ViewWindowManager.GetInstance().ReloadPreview();
        };

        buttonWindowStatus.Click += (_, _) =>
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

        buttonOpenWith.Click += (_, _) => OpenWithHelper.Open(_path);

        buttonReload.Visibility = SettingHelper.Get("ShowReload", false) ? Visibility.Visible : Visibility.Collapsed;

        buttonMore.Click += (_, _) => ToggleMoreMenu();

        // Set UI translations
        buttonTop.ToolTip = TranslationHelper.Get("MW_StayTop");
        buttonPin.ToolTip = TranslationHelper.Get("MW_PreventClosing");
        buttonOpenWith.ToolTip = TranslationHelper.Get("MW_OpenWithMenu");
        buttonReload.ToolTip = TranslationHelper.Get("MW_Reload", failsafe: "Reload");
        buttonMore.ToolTip = TranslationHelper.Get("MW_More", failsafe: "More");

        // v5.3.0: the caption is icon-only; screen readers need a name for each button.
        SetCaptionAutomationNames();
    }

    private bool HasVisibleOwnedWindow()
    {
        foreach (Window window in OwnedWindows)
        {
            if (window.IsVisible)
                return true;
        }

        return false;
    }

    private void SetCaptionAutomationNames()
    {
        (Button Button, string Fallback)[] buttons =
        [
            (buttonTop, "Stay on Top"),
            (buttonPin, "Prevent Closing"),
            (buttonOpenWith, "Open With"),
            (buttonOpen, "Open"),
            (buttonReload, "Reload"),
            (buttonMore, "More"),
            (buttonTheme, "Toggle Light/Dark Theme"),
            (buttonWindowStatus, "Maximize"),
            (buttonCloseWindow, "Close"),
        ];

        foreach (var (button, fallback) in buttons)
        {
            var name = button.ToolTip as string;
            System.Windows.Automation.AutomationProperties.SetName(
                button, string.IsNullOrWhiteSpace(name) ? fallback : name);
        }
    }

    /// <summary>
    /// v1.2.36: pay the one-time first-Show cost (HWND creation, layout, DWM
    /// backdrop) during startup idle, off-screen. The window stays "visible"
    /// off-screen; the first real preview re-positions it as a new window so
    /// it is centered correctly and never inherits the warm-up size.
    /// </summary>
    internal void WarmUp()
    {
        if (IsVisible)
            return;

        _warmShown = true;

        var restoreActivated = ShowActivated;
        ShowActivated = false;
        Opacity = 0d;
        Left = -32000;
        Top = -32000;
        Show();
        ShowActivated = restoreActivated;
    }

    public new void Close()
    {
        // A View callback queued by the previous file must not run against a window
        // that is being recycled for the next preview.
        _showGate.Invalidate();
        _contextLease.Detach();

        // Workaround to prevent DPI jump animation when closing window in .NET Framework 4.6.2
        // Safe to remove this line if QuickLookNext no longer targets .NET Framework 4.6.2
        Hide();

        base.Close();
    }

    private void ReplaceContextObject()
    {
        var previousContent = ContextObject?.ViewerContent;
        ContextObject = _contextLease.Replace(Themes.None);
        UpdateCaptionGlass();
        UpdatePendingContentHost();

        // Keep the visual attached while the window switches to the new context. The
        // new context starts with a null ViewerContent, so announcing it first made the
        // ContentControl detach the old WebView and attach it again on every switch -
        // visible as a flash through transparent pages such as Markdown.
        if (previousContent != null)
        {
            _restoringStaleContent = true;
            try
            {
                ContextObject.ViewerContent = previousContent;
            }
            finally
            {
                _restoringStaleContent = false;
            }
        }

        OnPropertyChanged(nameof(ContextObject));
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        var timing = App.IsTimingEnabled ? Stopwatch.StartNew() : null;
        WindowHelper.RemoveWindowControls(this);
        if (timing != null)
            App.RecordPreviewPhase($"source-init-controls ms={timing.Elapsed.TotalMilliseconds:0.0}", _path);

        // v5.2.0: publish the scale this window starts at (see DisplayScale).
        DisplayScale.Notify(VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (timing != null)
            App.RecordPreviewPhase($"source-init-scale ms={timing.Elapsed.TotalMilliseconds:0.0}", _path);

        // v5.2.0: the preview belongs to the screen it is on. A drag to another monitor and a
        // resolution / scaling change both make the size the plugin asked for an answer about the
        // wrong screen, so both re-fit (see RefitForCurrentScreen).
        LocationChanged += (_, _) => CheckForMonitorChange();

        _hwndSource = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        _hwndSource?.AddHook(WindowProcedure);

        if (_layeredAcrylic)
        {
            // v1.3.2: on a layered window there is no DWM glass to fill the
            // WindowChrome frame; the 1px glass thickness renders as a dark
            // line, so flatten it and clip the window to rounded corners.
            var chrome = WindowChrome.GetWindowChrome(this);
            if (chrome != null)
                chrome.GlassFrameThickness = new Thickness(0);

            ApplyLayeredWindowRegion();
        }
        if (timing != null)
            App.RecordPreviewPhase($"source-init-layered ms={timing.Elapsed.TotalMilliseconds:0.0}", _path);

        ApplyWindowBackgroundEffects();
        if (timing != null)
            App.RecordPreviewPhase($"source-init-backdrop ms={timing.Elapsed.TotalMilliseconds:0.0}", _path);

        if (SettingHelper.Get("HideTopBarByDefault", true, "QuickLookNext"))
            StartTopBarPolling();
        if (timing != null)
            App.RecordPreviewPhase($"source-init-topbar ms={timing.Elapsed.TotalMilliseconds:0.0}", _path);

        WriteTopBarDiag($"source-init hook={QuickLookNext.Helpers.PreviewMouseHook.GetInstance().IsInstalled} layered={_layeredAcrylic} " +
            $"setting={SettingHelper.Get("HideTopBarByDefault", true, "QuickLookNext")} polling={_topBarPollTimer != null}");
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);

        // v1.1.4: baseline the cursor position. WPF synthesizes MouseMove events
        // when the window opens or its content is replaced (preview switching)
        // while the cursor is stationary. We only treat a MouseMove as real when
        // the cursor screen position actually changes.
        if (GetCursorPos(out var pt))
        {
            _lastCursorX = pt.X;
            _lastCursorY = pt.Y;
            _hasLastCursor = true;
        }

        ApplyWindowBackgroundEffects();
    }

    /// <summary>
    /// Window messages replace SystemEvents here. WinForms Screen and SystemEvents
    /// both create process-wide hidden broadcast windows that can crash during
    /// Windows shutdown; WM_DISPLAYCHANGE already arrives on this window's UI
    /// thread and carries the event we need.
    /// </summary>
    private nint WindowProcedure(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        const int WM_DISPLAYCHANGE = 0x007E;
        const int WM_SIZING = 0x0214;
        const int WM_MOVING = 0x0216;
        const int WM_EXITSIZEMOVE = 0x0232;
        if ((message == WM_MOVING || message == WM_SIZING) && ContextObject != null)
            ContextObject.CenterPreviewOnMonitor = false;

        if (message == WM_SIZING)
            _userResizing = true;
        else if (message == WM_EXITSIZEMOVE && _userResizing)
        {
            _userResizing = false;
            _customWindowSize = new Size(ActualWidth, ActualHeight);
        }

        if (message != WM_DISPLAYCHANGE)
            return IntPtr.Zero;

        // A scaling change can arrive as a plain display-settings change as well; re-reporting the
        // window's scale is free when nothing changed (see DisplayScale.Notify).
        DisplayScale.Notify(VisualTreeHelper.GetDpi(this).PixelsPerDip);

        Dispatcher.BeginInvoke(new Action(RefitForCurrentScreen), DispatcherPriority.Loaded);
        return IntPtr.Zero;
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);

        if (_isFullscreen)
        {
            Dispatcher.BeginInvoke(new Action(() => this.BringToFront(Topmost)), DispatcherPriority.Render);
        }
    }

    private void ApplyWindowBackgroundEffects()
    {
        var useTransparency = SettingHelper.Get("UseTransparency", true)
            && SystemParameters.IsGlassEnabled
            && !App.IsGPUInBlacklist;
        var backdrop = GetBackdropOption();
        var customColor = SettingHelper.Get("WindowBackgroundColor", string.Empty, "QuickLookNext");

        var key = $"{useTransparency}|{backdrop}|{CurrentTheme}|{customColor}";
        if (string.Equals(key, _lastBackgroundKey, StringComparison.Ordinal))
            return;

        _lastBackgroundKey = key;
        // Only the acrylic branches set this back to true; every other material
        // (opaque preview, transparency off, Mica) must not report a stale success.
        _lastAcrylicOk = false;

        if (useTransparency)
        {
            ApplyBackdrop(backdrop);
        }
        else
        {
            SetGlassFrameThickness(1d);
            WindowHelper.DisableDwmBlur(this); // Fix white flash in dark mode
            Background = (Brush)FindResource("MainWindowBackgroundNoTransparent");
        }

        if (!string.IsNullOrEmpty(customColor))
        {
            try
            {
                Background = (Brush)new BrushConverter().ConvertFromString(customColor);
            }
            catch (Exception ex) when (ex is FormatException || ex is NotSupportedException)
            {
                // Ignore invalid color
            }
        }
    }

    private void SetGlassFrameThickness(double thickness)
    {
        var chrome = WindowChrome.GetWindowChrome(this);
        if (chrome != null)
            chrome.GlassFrameThickness = new Thickness(thickness);
    }

    private void ApplyBackdrop(SystembackdropType backdrop)
    {
        switch (backdrop)
        {
            case SystembackdropType.None:
                {
                    SetGlassFrameThickness(1d);
                    WindowHelper.DisableDwmBlur(this); // Fix white flash in dark mode
                    Background = (Brush)FindResource("MainWindowBackgroundNoTransparent");
                }
                break;

            case SystembackdropType.Auto:
            case SystembackdropType.Mica:
            default:
                if (App.IsWin11)
                {
                    if (Environment.OSVersion.Version >= new Version(10, 0, 22523))
                    {
                        SetGlassFrameThickness(1d);
                        WindowHelper.EnableBackdropMicaBlur(this, CurrentTheme == Themes.Dark);
                        Background = Brushes.Transparent;
                    }
                    else
                    {
                        SetGlassFrameThickness(1d);
                        WindowHelper.EnableMicaBlur(this, CurrentTheme == Themes.Dark);
                        Background = Brushes.Transparent;
                    }
                }
                else if (App.IsWin10)
                {
                    SetGlassFrameThickness(1d);
                    WindowHelper.EnableBlur(this);
                    Background = (Brush)FindResource("MainWindowBackground");
                }
                else
                {
                    Background = (Brush)FindResource("MainWindowBackgroundNoTransparent");
                }

                break;

            case SystembackdropType.Acrylic:
                if (App.IsWin11)
                {
                    // v1.3.5: WCA acrylic on the normal (non-layered) window.
                    // It blurs regardless of the activation state, unlike DWM
                    // SystembackdropType.Acrylic which turns into a solid tint
                    // while the preview is inactive. DWM keeps the native
                    // rounded corners, and the mouse wheel keeps its native
                    // routing, so both 1.3.2 defects are fixed at once.
                    SetGlassFrameThickness(0d);
                    WindowHelper.DisableDwmBlur(this); // clear previous DWM backdrop, restore rounded corners
                    _lastAcrylicOk = WindowHelper.EnableAcrylicBlur(this, GetAcrylicTintColor(), CurrentTheme == Themes.Dark, AcrylicTintOpacity);
                    Background = Brushes.Transparent;
                }
                else if (App.IsWin10)
                {
                    SetGlassFrameThickness(0d);
                    _lastAcrylicOk = WindowHelper.EnableAcrylicBlur(this, GetAcrylicTintColor(), CurrentTheme == Themes.Dark);
                    Background = Brushes.Transparent;
                }
                else
                {
                    Background = (Brush)FindResource("MainWindowBackgroundNoTransparent");
                }

                break;

            case SystembackdropType.Acrylic10:
                if (App.IsWin10 || App.IsWin11)
                {
                    SetGlassFrameThickness(0d);
                    WindowHelper.DisableDwmBlur(this); // Restore rounded corners on Windows 11
                    _lastAcrylicOk = WindowHelper.EnableAcrylicBlur(this, GetAcrylic10TintColor(), CurrentTheme == Themes.Dark, GetAcrylic10TintOpacity());
                    Background = GetAcrylic10TintLuminosityOpacityBackground(CurrentTheme == Themes.Dark);
                }
                else
                {
                    Background = (Brush)FindResource("MainWindowBackgroundNoTransparent");
                }

                break;

            case SystembackdropType.Acrylic11:
                if (App.IsWin11)
                {
                    // v1.3.5: same non-layered WCA recipe as Acrylic.
                    SetGlassFrameThickness(0d);
                    WindowHelper.DisableDwmBlur(this);
                    _lastAcrylicOk = WindowHelper.EnableAcrylicBlur(this, GetAcrylicTintColor(), CurrentTheme == Themes.Dark, AcrylicTintOpacity);
                    Background = Brushes.Transparent;
                }
                else if (App.IsWin10)
                {
                    SetGlassFrameThickness(0d);
                    _lastAcrylicOk = WindowHelper.EnableAcrylicBlur(this, GetAcrylicTintColor(), CurrentTheme == Themes.Dark);
                    Background = Brushes.Transparent;
                }
                else
                {
                    Background = (Brush)FindResource("MainWindowBackgroundNoTransparent");
                }

                break;

            case SystembackdropType.Tabbed:
                if (App.IsWin11 && Environment.OSVersion.Version >= new Version(10, 0, 22523))
                {
                    SetGlassFrameThickness(1d);
                    WindowHelper.EnableBackdropTabbedBlur(this, CurrentTheme == Themes.Dark);
                    Background = Brushes.Transparent;
                }
                else if (App.IsWin10)
                {
                    SetGlassFrameThickness(1d);
                    WindowHelper.EnableBlur(this);
                    Background = (Brush)FindResource("MainWindowBackground");
                }
                else
                {
                    Background = (Brush)FindResource("MainWindowBackgroundNoTransparent");
                }

                break;
        }
    }

    private Color GetAcrylicTintColor()
    {
        var customColor = SettingHelper.Get("WindowBackgroundColor", string.Empty, "QuickLookNext");

        if (!string.IsNullOrEmpty(customColor))
        {
            try
            {
                return ((SolidColorBrush)new BrushConverter().ConvertFromString(customColor)).Color;
            }
            catch (Exception ex) when (ex is FormatException || ex is NotSupportedException)
            {
                // Ignore invalid color
            }
        }

        return ((SolidColorBrush)FindResource("MainWindowBackground")).Color;
    }

    private Color GetAcrylic10TintColor()
    {
        var customColor = SettingHelper.Get("WindowBackgroundColor", string.Empty, "QuickLookNext");

        if (!string.IsNullOrEmpty(customColor))
        {
            try
            {
                return ((SolidColorBrush)new BrushConverter().ConvertFromString(customColor)).Color;
            }
            catch (Exception ex) when (ex is FormatException || ex is NotSupportedException)
            {
                // Ignore invalid color
            }
        }

        return CurrentTheme == Themes.Dark
            ? Color.FromRgb(0x17, 0x17, 0x17)
            : Color.FromRgb(0xF2, 0xF2, 0xF2);
    }

    private static double GetAcrylic10TintOpacity()
    {
        var acrylicTintOpacity = 0.7d;
        return acrylicTintOpacity;
    }

    private static Brush GetAcrylic10TintLuminosityOpacityBackground(bool isDarkTheme)
    {
        var acrylicTintLuminosityOpacity = 0.44d;
        var t = acrylicTintLuminosityOpacity * (isDarkTheme ? 0.6d : 1.25d);
        var v = isDarkTheme ? (byte)0x22 : (byte)0xE1;
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(t * 255d * 0.6d), v, v, v));
        brush.Freeze();
        return brush;
    }

    private static SystembackdropType GetBackdropOption()
    {
        // v1.2.10: default to Acrylic - the same frosted effect as the startup
        // notification popup. Mica/Tabbed remain available via the setting.
        var option = SettingHelper.Get("WindowBackdrop", nameof(SystembackdropType.Acrylic), "QuickLookNext")?.Trim();

        if (string.IsNullOrEmpty(option))
            return SystembackdropType.Auto;

        if (string.Equals(option, nameof(SystembackdropType.Acrylic), StringComparison.OrdinalIgnoreCase))
            return SystembackdropType.Acrylic;

        if (string.Equals(option, nameof(SystembackdropType.Tabbed), StringComparison.OrdinalIgnoreCase))
            return SystembackdropType.Tabbed;

        return Enum.TryParse(option, true, out SystembackdropType parsed)
            ? parsed
            : SystembackdropType.Auto;
    }

    /// <summary>
    /// v1.3.5: acrylic now renders through WCA
    /// (SetWindowCompositionAttribute) on a normal, non-layered window - the
    /// frosted glass shows while the window is inactive (the DWM backdrop API
    /// limitation that started the 1.3.1 layered experiment), while DWM's
    /// native rounded corners and the native WM_MOUSEWHEEL routing are kept.
    /// The 1.3.2 layered path remains in the code as a fallback (flip this to
    /// true) with a low-level mouse hook re-delivering wheel input.
    /// </summary>
    internal static bool ShouldUseLayeredAcrylic() => false;

    /// <summary>
    /// v1.3.2: keeps the rounded window region in sync with the window size
    /// and state. The region is what gives a layered window its Win11-style
    /// corners (DWM corner preference does not apply to layered windows).
    /// </summary>
    private void ApplyLayeredWindowRegion()
    {
        if (!_layeredAcrylic)
            return;

        if (WindowState == WindowState.Maximized || _isFullscreen)
            WindowHelper.ClearWindowRegion(this);
        else
            WindowHelper.SetRoundedWindowRegion(this, 8);
    }

    private void ToggleTheme(object sender, RoutedEventArgs e)
    {
        ApplyTheme(CurrentTheme == Themes.Dark ? Themes.Light : Themes.Dark);
    }

    /// <summary>
    /// v1.3.6: apply a theme choice (System/Light/Dark) to the open preview
    /// and persist it for future previews. Used by the tray menu's theme
    /// section and the caption-bar toggle button.
    /// </summary>
    internal void ApplyTheme(Themes newTheme)
    {
        // ContextObject.Theme triggers SwitchTheme (window + backdrop + theme state).
        ContextObject.Theme = newTheme;

        // Persist the choice so future previews start with it.
        SettingHelper.Set("LastTheme", (int)newTheme, "QuickLookNext");
        SettingHelper.Set("LastTheme", (int)newTheme, "QuickLook.Plugin.ImageViewer");

        // Re-render the current preview so web content (WebView2) picks up the
        // new PreferredColorScheme / theme.
        if (IsVisible)
            ViewWindowManager.GetInstance().ReloadPreview();
    }

    /// <summary>
    /// v5.3.0: the caption carries the plugin's title, which for an image is
    /// "6000×4000: name.png". The size is context and the name is the subject, so the prefix is
    /// drawn in the secondary colour - the line used to read as one flat string.
    /// </summary>
    private void UpdateCaptionTitle(string title)
    {
        if (titleAreaText is null)
            return;

        titleAreaText.Inlines.Clear();

        if (string.IsNullOrEmpty(title))
            return;

        var separator = title.IndexOf(": ", StringComparison.Ordinal);
        if (separator <= 0 || separator > 32)
        {
            titleAreaText.Inlines.Add(new Run(title));
            return;
        }

        titleAreaText.Inlines.Add(new Run(title[..(separator + 1)])
        {
            Foreground = (Brush)FindResource("CaptionTitleSecondaryBrush"),
        });
        titleAreaText.Inlines.Add(new Run(" " + title[(separator + 2)..]));
    }

    private void ShowWindowCaptionContainer(object sender, MouseEventArgs e)
    {
        if (!GetCursorPos(out var pt))
            return;

        if (!_hasLastCursor)
        {
            _hasLastCursor = true;
            _lastCursorX = pt.X;
            _lastCursorY = pt.Y;
            return;
        }

        // Synthetic MouseMove (window opened/moved under a stationary cursor)
        // carries the same cursor position; ignore it.
        if (pt.X == _lastCursorX && pt.Y == _lastCursorY)
            return;

        _lastCursorX = pt.X;
        _lastCursorY = pt.Y;

        // v1.3.6: "HideTopBarByDefault" (toggleable from the tray menu, on by default) - moving the mouse
        // inside the content area no longer pops the top bar up; entering the window's top caption zone is
        // detected by the low-level mouse hook and shows it instead (the top 32 px is the draggable
        // WindowChrome region, so WPF never sees a MouseMove there).
        // Turning the option off restores the old behaviour (any mouse movement shows the bar).
        if (SettingHelper.Get("HideTopBarByDefault", true, "QuickLookNext"))
            return;

        // v5.4.0: goes through the same guard as the poll - the leg work (and the decision about
        // when to hide again) lives in RevealTopBar / the hide watch.
        RevealTopBar();
    }

    /// <summary>
    /// v5.3.0: the bar's fade is decoration, so it only runs when Windows is allowed to animate
    /// (the accessibility "Animation effects" switch, reported by SystemParameters). With motion
    /// off the bar appears and disappears instantly - see <see cref="Helpers.Motion"/>.
    /// </summary>
    private void ShowCaptionBar()
    {
        _topBarShown = true;
        StartTopBarHideWatch();

        if (!Helpers.Motion.IsEnabled)
        {
            windowCaptionContainer.Opacity = 1d;
            return;
        }

        ((Storyboard)windowCaptionContainer.FindResource("ShowCaptionContainerStoryboard")).Begin();
    }

    private void HideCaptionBar()
    {
        _topBarShown = false;
        StopTopBarHideWatch();

        // Test hook: with /test-preview-diag this line proves the bar was hidden *and* why it
        // stopped being hidden while the cursor stayed on it.
        WriteTopBarDiag("hide-begin-storyboard");

        if (!Helpers.Motion.IsEnabled)
        {
            windowCaptionContainer.Opacity = 0d;
            return;
        }

        ((Storyboard)windowCaptionContainer.FindResource("HideCaptionContainerStoryboard")).Begin();
    }

    /// <summary>
    /// v5.4.0: once the bar is up, this repeating tick decides when it goes away - and only when
    /// the pointer is not resting on the bar (see <see cref="HideTopBarIfIdle"/>). The delay used
    /// to live inside the hide storyboard, which could not be called off: the reveal poll fired
    /// again while the fade was running, and the bar pulsed for as long as the cursor stayed on it.
    /// </summary>
    private void StartTopBarHideWatch()
    {
        if (_topBarHideTimer == null)
        {
            _topBarHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _topBarHideTimer.Tick += (_, _) => HideTopBarIfIdle();
        }

        _topBarHideTimer.Start();
    }

    private void StopTopBarHideWatch()
    {
        _topBarHideTimer?.Stop();
    }

    /// <summary>
    /// v5.4.0: hides the bar, but only when that is what the user's cursor asks for - a bar the
    /// plugin wants visible, or one the pointer is resting on, stays where it is.
    /// </summary>
    private void HideTopBarIfIdle()
    {
        var pointerInTopZone = GetCursorPos(out var pt) && IsPointInTopZone(pt.X, pt.Y);

        // The rule lives in TopBarVisibility so it can be tested: a plugin that keeps the bar up,
        // or a pointer that is still resting on it, means "leave it alone".
        if (!Helpers.TopBarVisibility.ShouldHide(ContextObject.TitlebarAutoHide, _topBarShown, pointerInTopZone))
            return;

        HideCaptionBar();
    }

    /// <summary>
    /// v1.3.6: apply the "HideTopBarByDefault" mode to the open preview right
    /// away (used by the tray menu toggle). Plugin-driven always-visible bars
    /// (e.g. paused video controls) are left alone.
    /// </summary>
    internal void ApplyTopBarMode()
    {
        if (!ContextObject.TitlebarAutoHide)
            return;

        if (SettingHelper.Get("HideTopBarByDefault", true, "QuickLookNext"))
        {
            StartTopBarPolling();
            HideCaptionBar();
        }
        else
        {
            StopTopBarPolling();
            // The hook stays: the back/forward buttons still need it when the top bar is visible.
        }
    }



    /// <summary>
    /// v1.3.6: start polling the cursor so the top bar can reveal when the
    /// cursor enters the top caption zone (the "HideTopBarByDefault" mode). The
    /// poll only runs while the preview window is visible, so its cost is a
    /// single GetCursorPos + rect check every 100 ms.
    /// </summary>
    private void StartTopBarPolling()
    {
        if (_warmShown || _topBarPollTimer != null)
            return;

        _topBarPollTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(100),
        };
        _topBarPollTimer.Tick += (_, _) =>
        {
            if (!IsVisible || !SettingHelper.Get("HideTopBarByDefault", true, "QuickLookNext"))
                return;

            if (GetCursorPos(out var pt) && IsPointInTopZone(pt.X, pt.Y))
                RevealTopBar();
        };
        _topBarPollTimer.Start();
    }

    private void StopTopBarPolling()
    {
        _topBarPollTimer?.Stop();
        _topBarPollTimer = null;
    }

    /// <summary>
    /// v1.3.6: reveals the top bar (only when the plugin allows auto-hide).
    /// Called from the mouse hook, which runs on the UI thread; the animation
    /// is dispatched at Render priority so it starts on the next frame.
    /// </summary>
    private void RevealTopBar()
    {
        if (!ContextObject.TitlebarAutoHide)
        {
            WriteTopBarDiag("reveal-skip no-autohide");
            return;
        }

        // v5.4.0: while the pointer stays on the bar there is nothing to do - re-beginning the
        // fade every 100 ms is what made it blink.
        if (_topBarShown)
        {
            WriteTopBarDiag("reveal-skip already-shown");
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (_topBarShown)
            {
                WriteTopBarDiag("reveal-skip already-shown");
                return;
            }

            WriteTopBarDiag("reveal-begin-storyboard");
            ShowCaptionBar();
            WriteTopBarDiag($"geo h={windowCaptionContainer.Height} ah={windowCaptionContainer.ActualHeight} " +
                $"w={windowCaptionContainer.ActualWidth} vis={windowCaptionContainer.IsVisible} " +
                $"render={windowCaptionContainer.RenderSize} root={new WindowInteropHelper(this).Handle.ToInt64():X}");
        }, DispatcherPriority.Render);
    }

    /// <summary>
    /// v1.3.6: test hook - append a top-bar reveal diagnostic line (only when
    /// /test-preview-diag is active; writes are throttled to avoid spam).
    /// </summary>
    private void WriteTopBarDiag(string line)
    {
        if (!App.IsPreviewDiagEnabled)
            return;

        try
        {
            var file = System.IO.Path.Combine(App.SmokeDir, "topbar-hook.txt");
            System.IO.File.AppendAllText(file, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
        }
        catch
        {
            // diagnostics must never affect the preview
        }
    }

    /// <summary>
    /// v1.3.6: whether the cursor is inside the window's top caption zone
    /// (the bar height plus a small tolerance, DPI-aware).
    /// </summary>
    private bool IsPointInTopZone(int x, int y)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !User32.GetWindowRect(hwnd, out var rect))
            return false;

        if (x < rect.Left || x > rect.Right || y < rect.Top || y > rect.Bottom)
            return false;

        var scale = User32.GetDpiForWindow(hwnd) / 96d;
        // Use the configured Height instead of ActualHeight: the bar starts at
        // opacity 0 and ActualHeight can report 0 before/while hidden, which
        // would shrink the reveal zone to almost nothing.
        var barHeight = double.IsNaN(windowCaptionContainer.Height)
            ? windowCaptionContainer.ActualHeight
            : windowCaptionContainer.Height;
        var zoneHeight = (barHeight + 12) * scale;
        return y <= rect.Top + zoneHeight;
    }



    /// <summary>
    /// v1.3.5: test hook - reports the backdrop render path used by the last
    /// ApplyBackdrop call so smoke tests can assert the WCA acrylic succeeded
    /// and the window stayed non-layered (rounded corners + wheel routing).
    /// </summary>
    internal string DiagnoseBackdrop() =>
        $"layered={_layeredAcrylic} accent-ok={_lastAcrylicOk}";

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

}
