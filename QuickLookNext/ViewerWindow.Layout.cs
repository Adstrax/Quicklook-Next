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
using QuickLook.Common.NativeMethods;
using QuickLook.Common.Plugin;
using QuickLook.Common.Plugin.MoreMenu;
using QuickLookNext.Helpers;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using Wpf.Ui.Violeta.Controls;
using MenuItem = System.Windows.Controls.MenuItem;

namespace QuickLookNext;

public partial class ViewerWindow
{
    private void PositionWindow(Size size)
    {
        // If the window is now maximized, do not move it
        if (WindowState == WindowState.Maximized)
            return;

        var timing = Stopwatch.StartNew();
        size = ApplyPreviewMinimumSize(size);

        // v1.2.36: the first real preview after the off-screen warm-up must
        // still use new-window centering (the warm-up rect is off-screen and
        // must not become the "old centre" for the resize math).
        var newRect = IsLoaded && !_warmShown
            ? ResizeAndCentreExistingWindow(size)
            : ResizeAndCentreNewWindow(size);
        var calcMs = timing.Elapsed.TotalMilliseconds;

        // v6.0.0: switching between two Markdown files asks for the size the window
        // already has. MoveWindow still forces DWM to recompose the whole window,
        // which is visible as a flash through the transparent page.
        if (IsLoaded && !_warmShown && IsSamePlacement(newRect))
            return;

        timing.Restart();
        this.MoveWindow(newRect.Left, newRect.Top, newRect.Width, newRect.Height);
        var moveMs = timing.Elapsed.TotalMilliseconds;

        if (App.IsTimingEnabled)
        {
            App.RecordPreviewPhase(
                $"position-detail warm={_warmShown} loaded={IsLoaded} calc={calcMs:0.0} move={moveMs:0.0}",
                _path ?? string.Empty);
        }

        WriteWindowRectDiag(size, DesktopSizeForNextPlacement());
    }

    /// <summary>
    /// v6.0.0: <paramref name="rect"/> holds the location in pixels and the size in
    /// DIPs (see <see cref="ResizeAndCentreExistingWindow"/>).
    /// </summary>
    private bool IsSamePlacement(Rect rect)
    {
        if (_warmShown)
            return false;

        var current = this.GetWindowRectInPixel();

        return Math.Abs(rect.Width - Width) <= 0.5 &&
               Math.Abs(rect.Height - Height) <= 0.5 &&
               Math.Abs(rect.Left - current.Left) <= 1 &&
               Math.Abs(rect.Top - current.Top) <= 1;
    }

    /// <summary>
    /// v5.0.10 (QL-Win/QuickLook#827): the monitor a window-sized request is
    /// measured against - which is the monitor the placement below is going to
    /// use. A new-window placement centres on the monitor of the foreground
    /// window (the source the user is previewing from), while an existing
    /// window keeps its position and is only pulled back onto its own monitor.
    /// </summary>
    private Size DesktopSizeForNextPlacement()
    {
        return IsLoaded && !_warmShown
            ? GetDesktopSizeInDip(new WindowInteropHelper(this).Handle)
            : GetTargetDesktopSizeInDip();
    }

    /// <summary>
    /// v5.0.10 (QL-Win/QuickLook#827): the monitor the preview is going to be
    /// shown on, in DIP. The preview never activates, so the foreground window
    /// is normally the Explorer (or other source) window the user is previewing
    /// from - the same window <see cref="ResizeAndCentreNewWindow"/> centres on.
    /// Falls back to the preview window's own monitor, then to the primary one.
    /// </summary>
    private Size GetTargetDesktopSizeInDip()
    {
        var hwnd = User32.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            hwnd = new WindowInteropHelper(this).Handle;

        if (hwnd == IntPtr.Zero)
            return new Size(SystemParameters.WorkArea.Width, SystemParameters.WorkArea.Height);

        return GetDesktopSizeInDip(hwnd);
    }

    /// <summary>
    /// v5.0.10: working area of the monitor that hosts <paramref name="hwnd"/>,
    /// converted from pixels to DIP with that same monitor's scale factor.
    /// </summary>
    private static Size GetDesktopSizeInDip(nint hwnd)
    {
        var desktop = WindowHelper.GetDesktopRectFromWindowInPixel(hwnd);
        var scale = DisplayDeviceHelper.GetScaleFactorFromWindow(hwnd);

        if (scale.Horizontal <= 0f || scale.Vertical <= 0f)
            return new Size(desktop.Width, desktop.Height);

        return new Size(desktop.Width / scale.Horizontal, desktop.Height / scale.Vertical);
    }

    private Rect ResizeAndCentreExistingWindow(Size size)
    {
        // Align window just like in macOS ...
        //
        // |10%|    80%    |10%|
        // |---|-----------|---|---
        // |TL |     T     |TR |10%
        // |---|-----------|---|---
        // |   |           |   |
        // |L  |     C     | R |80%
        // |   |           |   |
        // |---|-----------|---|---
        // |LB |     B     |RB |10%
        // |---|-----------|---|---

        // v5.5.0: the layout rule moved to Helpers/WindowPlacement (pure, unit tested) - the
        // window keeps the DIP size and only takes the location from it.
        var scale = DisplayDeviceHelper.GetScaleFactorFromWindow(this);
        var desktop = WindowHelper.GetDesktopRectFromWindowInPixel(this);
        var location = ContextObject.CenterPreviewOnMonitor
            ? WindowPlacement.CenterOnMonitor(size, scale, desktop)
            : WindowPlacement.PlaceNearExisting(this.GetWindowRectInPixel(), size, scale, desktop);

        // Return absolute location and relative size
        return new Rect(location, size);
    }

    private Rect ResizeAndCentreNewWindow(Size size)
    {
        var desktopRect = WindowHelper.GetCurrentDesktopRectInPixel();
        var scale = DisplayDeviceHelper.GetCurrentScaleFactor();
        var pxLocation = WindowPlacement.CenterOnMonitor(size, scale, desktopRect);

        // Return absolute location and relative size
        return new Rect(pxLocation, size);
    }

    /// <summary>
    /// v3.31.0: handles <see cref="ContextObject.ApplyPreferredSizeNow"/> - a
    /// plugin that measured its content asks the window to follow the new
    /// <see cref="ContextObject.PreferredSize"/> immediately. Replaces the
    /// reflection call plugins used to make into this window.
    /// </summary>
    private void ApplyResizeRequest(Size size)
    {
        // A maximized window keeps its size (same rule as PositionWindow).
        if (!IsLoaded || WindowState == WindowState.Maximized)
            return;

        // A plugin that measures asynchronously can reveal the real preview window as soon as its
        // content size is known, without waiting for the first bitmap/frame to finish rendering.
        if (_warmWindowAwaitingReveal)
        {
            RevealWarmWindow();
            return;
        }

        // v5.0.10 (#827): the plugin measured its content for the monitor the
        // preview was opened on, and this window is that window - keep it on
        // that screen instead of letting it grow past the edges.
        size = PreviewWindowSizing.ClampToDesktop(
            size, GetDesktopSizeInDip(new WindowInteropHelper(this).Handle));

        var newRect = ResizeAndCentreExistingWindow(size);

        if (IsSamePlacement(newRect))
            return;

        this.MoveWindow(newRect.Left, newRect.Top, newRect.Width, newRect.Height);
    }

    /// <summary>
    /// v5.0.10 (QL-Win/QuickLook#827): Windows keeps a window's *physical* size
    /// when it moves to a monitor with a different scale factor, so the size in
    /// DIP changes on the way - and a preview that was comfortably sized on a
    /// 250% 4K panel becomes a window several monitors wide the moment the same
    /// physical size lands on a 100% 1080p screen. Whenever the DPI of this
    /// window changes, pull it back onto the monitor it is now on.
    /// </summary>
    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);

        // v5.2.0: the one place that is guaranteed to hear about a scaling change (see
        // DisplayScale) - WebView2 hosts and their parked controls read it from here.
        DisplayScale.Notify(newDpi.PixelsPerDip);

        if (!IsLoaded || WindowState == WindowState.Maximized || _isFullscreen)
            return;

        // The size and position Win32 proposed arrive with this same message;
        // re-fit once the layout has settled on them.
        Dispatcher.BeginInvoke(new Action(RefitForCurrentScreen), DispatcherPriority.Loaded);
    }

    /// <summary>
    /// Which monitor the window was last seen on, so a move to another one can be told apart
    /// from the stream of <see cref="Window.LocationChanged"/> events a drag produces.
    /// </summary>
    private string _lastMonitorDevice;

    /// <summary>
    /// v5.2.0: the window may have been dragged to another monitor. Only that (or the very first
    /// report) is interesting - the event fires on every pixel of a drag.
    /// </summary>
    private void CheckForMonitorChange()
    {
        if (!IsLoaded || WindowState == WindowState.Maximized || _isFullscreen)
            return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        var device = WindowHelper.GetMonitorDeviceNameFromWindow(hwnd);
        if (string.IsNullOrEmpty(device))
            return;

        if (_lastMonitorDevice == null)
        {
            _lastMonitorDevice = device;
            return;
        }

        if (string.Equals(_lastMonitorDevice, device, StringComparison.OrdinalIgnoreCase))
            return;

        _lastMonitorDevice = device;
        RefitForCurrentScreen();
    }

    /// <summary>
    /// v5.2.0: the screen the window sits on changed - another monitor, another scale factor or
    /// another resolution. The size the plugin asked for was an answer about the *old* screen, so
    /// the question is asked again (see <see cref="ContextObject.RefitToHostDesktop"/>) and the
    /// window follows, clamped so it can never hang over the edge of the screen it is on.
    /// <para>
    /// v5.0.10: before that, this only pulled an oversized window back (the #827 "spans three
    /// monitors" case), which is still the last step here.
    /// </para>
    /// </summary>
    private void RefitForCurrentScreen()
    {
        if (!IsLoaded || WindowState == WindowState.Maximized || _isFullscreen)
            return;

        // The warm-up window is "shown" off-screen before the first preview; there is nothing to
        // re-fit for it.
        if (string.IsNullOrEmpty(_path))
            return;

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
            return;

        var desktop = GetDesktopSizeInDip(hwnd);

        // The plugin's fit measured the old screen; hand it the new one and ask again. A plugin
        // that set a fixed size returns false and is simply clamped below, and a size the user
        // dragged themselves wins over both (see ComputeWindowSize).
        ContextObject.HostDesktopSize = desktop;
        ContextObject.RefitToHostDesktop();

        var size = PreviewWindowSizing.ClampToDesktop(ComputeWindowSize(clampToDesktop: true), desktop);
        if (ContextObject.FitMinimumWindowToContent)
            size = ApplyPreviewMinimumSize(size);

        if (Math.Abs(size.Width - Width) <= 0.5d && Math.Abs(size.Height - Height) <= 0.5d)
            return;

        var newRect = ResizeAndCentreExistingWindow(size);

        this.MoveWindow(newRect.Left, newRect.Top, newRect.Width, newRect.Height);

        WriteWindowRectDiag(size, desktop);
    }

    /// <summary>
    /// v5.0.10 (#827): test hook - record where the preview window ended up
    /// after a placement, together with the monitor it was measured against.
    /// On a single-monitor machine these numbers must be exactly the ones from
    /// before the fix; on a mixed-DPI machine the window rect has to stay
    /// inside <c>monitorPx</c>. Enabled by the /test-preview-diag switch.
    /// </summary>
    private void WriteWindowRectDiag(Size size, Size desktop)
    {
        if (!App.IsPreviewDiagEnabled)
            return;

        try
        {
            var rect = this.GetWindowRectInPixel();
            var hwnd = new WindowInteropHelper(this).Handle;
            var monitor = hwnd == IntPtr.Zero
                ? new Rect()
                : WindowHelper.GetDesktopRectFromWindowInPixel(hwnd);

            Directory.CreateDirectory(App.SmokeDir);
            File.WriteAllText(Path.Combine(App.SmokeDir, "preview-rect.txt"),
                $"dip={size.Width:0.##}x{size.Height:0.##}{Environment.NewLine}" +
                $"px={rect.Width:0}x{rect.Height:0} at=({rect.Left:0},{rect.Top:0}){Environment.NewLine}" +
                $"monitorPx=({monitor.Left:0},{monitor.Top:0},{monitor.Width:0},{monitor.Height:0}){Environment.NewLine}" +
                $"desktopDip={desktop.Width:0.##}x{desktop.Height:0.##}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            Debug.WriteLine(ex.Message);
        }
    }

    private Size ApplyPreviewMinimumSize(Size size)
    {
        var minWidth = _defaultMinimumSize.Width;
        var minHeight = _defaultMinimumSize.Height;
        if (ContextObject.FitMinimumWindowToContent)
        {
            minWidth = Math.Min(minWidth, size.Width);
            minHeight = Math.Min(minHeight, size.Height);
        }

        MinWidth = minWidth;
        MinHeight = minHeight;
        return new Size(Math.Max(minWidth, size.Width), Math.Max(minHeight, size.Height));
    }

    private Size ComputeWindowSize(bool clampToDesktop = false)
    {
        var newHeight = ContextObject.PreferredSize.Height + BorderThickness.Top + BorderThickness.Bottom +
                        (ContextObject.TitlebarOverlap ? 0 : windowCaptionContainer.Height);
        var newWidth = ContextObject.PreferredSize.Width + BorderThickness.Left + BorderThickness.Right;

        var newSize = new Size(newWidth, newHeight);

        // If the user has adjusted the window size, keep it
        // v5.0.4: ...but only for previews that can be resized at all - the audio panel and
        // the info panel ask for a fixed size (CanResize = false) and must not inherit a
        // remembered 1920x1080.
        if (_customWindowSize != Size.Empty && ContextObject.CanResize)
            return _customWindowSize;

        // v5.0.10 (#827): last guard between a plugin's desired size and the
        // screen. A plugin may ask for a fixed size, or ask at a moment when the
        // monitor under the cursor has already changed; whatever the reason,
        // the window must never be larger than the monitor it is placed on -
        // that is exactly how a large landscape image ended up stretching
        // across three monitors. A size the user dragged themselves is left
        // alone (returned above): that is their choice, not a sizing error.
        return clampToDesktop
            ? PreviewWindowSizing.ClampToDesktop(newSize, DesktopSizeForNextPlacement())
            : newSize;
    }
}
