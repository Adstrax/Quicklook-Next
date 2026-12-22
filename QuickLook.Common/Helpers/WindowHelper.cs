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
using QuickLook.Common.NativeMethods;
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace QuickLook.Common.Helpers;

public static class WindowHelper
{
    public enum WindowCompositionAttribute
    {
        WcaAccentPolicy = 19,
    }

    // Some features need a real HWND without showing UI to the user - the warm
    // WebView2 controls live in such a window. Mark those hosts explicitly so
    // lifecycle code can distinguish them from a real dialog or tool window.
    private static readonly DependencyProperty IsInternalHostProperty =
        DependencyProperty.RegisterAttached(
            "IsInternalHost",
            typeof(bool),
            typeof(WindowHelper),
            new FrameworkPropertyMetadata(false));

    public static void SetIsInternalHost(Window window, bool value)
    {
        window.SetValue(IsInternalHostProperty, value);
    }

    public static bool GetIsInternalHost(Window window)
    {
        return (bool)window.GetValue(IsInternalHostProperty);
    }

    public static Size GetCurrentDesktopSize()
    {
        var scale = DisplayDeviceHelper.GetCurrentScaleFactor();
        var rect = GetCurrentDesktopRectInPixel();

        return new Size(rect.Width / scale.Horizontal, rect.Height / scale.Vertical);
    }

    public static Rect GetCurrentDesktopRectInPixel()
    {
        return GetDesktopRectFromWindowInPixel(User32.GetForegroundWindow());
    }

    public static Rect GetDesktopRectFromWindowInPixel(Window window)
    {
        return GetDesktopRectFromWindowInPixel(new WindowInteropHelper(window).Handle);
    }

    public static Rect GetDesktopRectFromWindowInPixel(nint hwnd)
    {
        return GetMonitorRectFromWindowInPixel(hwnd, workingArea: true);
    }

    public static Rect GetMonitorBoundsFromWindowInPixel(nint hwnd)
    {
        return GetMonitorRectFromWindowInPixel(hwnd, workingArea: false);
    }

    public static string GetMonitorDeviceNameFromWindow(nint hwnd)
    {
        var monitor = User32.MonitorFromWindow(hwnd, User32.MonitorDefaults.TONEAREST);
        var info = new User32.MONITORINFOEX
        {
            cbSize = (uint)Marshal.SizeOf<User32.MONITORINFOEX>()
        };

        return monitor != IntPtr.Zero && User32.GetMonitorInfo(monitor, ref info)
            ? info.szDevice
            : null;
    }

    private static Rect GetMonitorRectFromWindowInPixel(nint hwnd, bool workingArea)
    {
        // WinForms Screen permanently hooks SystemEvents on first use and never
        // unsubscribes. That hidden event window can crash during Windows
        // shutdown, so monitor geometry is queried directly through User32.
        var monitor = User32.MonitorFromWindow(hwnd, User32.MonitorDefaults.TONEAREST);
        var info = new User32.MONITORINFOEX
        {
            cbSize = (uint)Marshal.SizeOf<User32.MONITORINFOEX>()
        };

        if (monitor != IntPtr.Zero && User32.GetMonitorInfo(monitor, ref info))
            return ToRect(workingArea ? info.rcWork : info.rcMonitor);

        if (workingArea)
        {
            var work = new User32.RECT();
            if (SystemParametersInfo(SPI_GETWORKAREA, 0, ref work, 0))
                return ToRect(work);
        }

        return new Rect(0, 0, GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN));
    }

    private static Rect ToRect(User32.RECT rect)
    {
        return new Rect(
            rect.Left,
            rect.Top,
            Math.Max(0, rect.Right - rect.Left),
            Math.Max(0, rect.Bottom - rect.Top));
    }

    private const uint SPI_GETWORKAREA = 0x0030;
    private const int SM_CXSCREEN = 0;
    private const int SM_CYSCREEN = 1;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SystemParametersInfo(
        uint action,
        uint param,
        ref User32.RECT value,
        uint winIni);

    [DllImport("user32.dll")]
    private static extern int GetSystemMetrics(int index);

    public static void BringToFront(this Window window, bool keep)
    {
        var handle = new WindowInteropHelper(window).Handle;
        keep |= window.Topmost;

        User32.SetWindowPos(handle, User32.HWND_TOPMOST, 0, 0, 0, 0,
            User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);

        if (!keep)
            User32.SetWindowPos(handle, User32.HWND_NOTOPMOST, 0, 0, 0, 0,
                User32.SWP_NOMOVE | User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
    }

    public static void MoveWindow(this Window window,
        double pxLeft,
        double pxTop,
        double width,
        double height) => MoveWindow(window, pxLeft, pxTop, width, height, repaint: true);

    public static void MoveWindow(this Window window, double pxLeft, double pxTop,
        double width, double height, bool repaint)
    {
        var handle = new WindowInteropHelper(window).EnsureHandleSafe();

        // scale the size to the primary display
        TransformToPixels(window, width, height,
            out var pxWidth, out var pxHeight);

        // Use absolute location and relative size. WPF will scale the size to the target display
        User32.MoveWindow(handle, (int)Math.Round(pxLeft), (int)Math.Round(pxTop), pxWidth, pxHeight, repaint);
    }

    public static Rect GetWindowRectInPixel(this Window window)
    {
        var handle = new WindowInteropHelper(window).EnsureHandleSafe();

        User32.GetWindowRect(handle, out User32.RECT nRect);

        return new Rect(new Point(nRect.Left, nRect.Top), new Point(nRect.Right, nRect.Bottom));
    }

    private static void TransformToPixels(this Visual visual,
        double unitX,
        double unitY,
        out int pixelX,
        out int pixelY)
    {
        Matrix matrix;
        var source = PresentationSource.FromVisual(visual);
        if (source != null)
            matrix = source.CompositionTarget.TransformToDevice;
        else
            using (var src = new HwndSource(new HwndSourceParameters()))
            {
                matrix = src.CompositionTarget.TransformToDevice;
            }

        pixelX = (int)Math.Round(matrix.M11 * unitX);
        pixelY = (int)Math.Round(matrix.M22 * unitY);
    }

    public static bool IsForegroundWindowBelongToSelf()
    {
        var hwnd = User32.GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return false;

        User32.GetWindowThreadProcessId(hwnd, out var procId);
        return procId == Process.GetCurrentProcess().Id;
    }

    public static void SetNoactivate(this Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        _ = User32.SetWindowLong(hwnd, User32.GWL_EXSTYLE,
            User32.GetWindowLong(hwnd, User32.GWL_EXSTYLE) |
            User32.WS_EX_NOACTIVATE);
    }

    public static void RemoveWindowControls(this Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        _ = User32.SetWindowLong(hwnd, User32.GWL_STYLE,
            User32.GetWindowLong(hwnd, User32.GWL_STYLE) &
            ~User32.WS_SYSMENU);
    }

    public static void EnableBlur(Window window)
    {
        var accent = new AccentPolicy();
        var accentStructSize = Marshal.SizeOf(accent);
        accent.AccentState = AccentState.AccentEnableBlurbehind;
        accent.AccentFlags = 2;
        accent.GradientColor = 0x99FFFFFF;

        var accentPtr = Marshal.AllocHGlobal(accentStructSize);
        Marshal.StructureToPtr(accent, accentPtr, false);

        var data = new WindowCompositionAttributeData
        {
            Attribute = WindowCompositionAttribute.WcaAccentPolicy,
            SizeOfData = accentStructSize,
            Data = accentPtr
        };

        User32.SetWindowCompositionAttribute(new WindowInteropHelper(window).Handle, ref data);

Marshal.FreeHGlobal(accentPtr);
}

    // v5.0.2: ACCENT_ENABLE_HOSTBACKDROP (accent state 5) was tried in 5.0.0/5.0.1 for the
    // menu surfaces and read as a fully transparent pane on screen; the helper for it is
    // gone again and every surface paints this acrylic.
    public static bool EnableAcrylicBlur(Window window, Color tintColor, bool isDarkTheme, double tintOpacity = 0.7d)
    {
        window.Background = Brushes.Transparent;

        var hwnd = new WindowInteropHelper(window).EnsureHandleSafe();

        if (!window.AllowsTransparency && hwnd != IntPtr.Zero && HwndSource.FromHwnd(hwnd) is HwndSource hwndSource)
        {
            hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
        }

        if (Environment.OSVersion.Version >= new Version(10, 0, 22000))
        {
            var captionColor = -2;
            Dwmapi.DwmSetWindowAttribute(hwnd, (uint)Dwmapi.WindowAttribute.CaptionColor, ref captionColor, Marshal.SizeOf(typeof(int)));
        }

        SetImmersiveDarkMode(hwnd, isDarkTheme);

        var margins = new Dwmapi.Margins(-1, -1, -1, -1);
        Dwmapi.DwmExtendFrameIntoClientArea(hwnd, ref margins);

        var accent = new AccentPolicy();
        var accentStructSize = Marshal.SizeOf(accent);
        accent.AccentState = AccentState.AccentEnableAcrylicblurbehind;
        accent.GradientColor = ToAbgr(tintColor, tintOpacity);

        var accentPtr = Marshal.AllocHGlobal(accentStructSize);
        Marshal.StructureToPtr(accent, accentPtr, false);

        var data = new WindowCompositionAttributeData
        {
            Attribute = WindowCompositionAttribute.WcaAccentPolicy,
            SizeOfData = accentStructSize,
            Data = accentPtr
        };

        // SetWindowCompositionAttribute returns a Win32 BOOL: nonzero = success.
        var ok = User32.SetWindowCompositionAttribute(hwnd, ref data) != 0;

        Marshal.FreeHGlobal(accentPtr);
        return ok;
    }

    public static void DisableDwmBlur(Window window)
    {
        var accent = new AccentPolicy();
        var accentStructSize = Marshal.SizeOf(accent);
        accent.AccentState = AccentState.AccentDisabled;

        var accentPtr = Marshal.AllocHGlobal(accentStructSize);
        Marshal.StructureToPtr(accent, accentPtr, false);

        var data = new WindowCompositionAttributeData
        {
            Attribute = WindowCompositionAttribute.WcaAccentPolicy,
            SizeOfData = accentStructSize,
            Data = accentPtr
        };

        var hwnd = new WindowInteropHelper(window).EnsureHandleSafe();
        User32.SetWindowCompositionAttribute(hwnd, ref data);

        Marshal.FreeHGlobal(accentPtr);

        var margins = new Dwmapi.Margins(0, 0, 0, 0);
        Dwmapi.DwmExtendFrameIntoClientArea(hwnd, ref margins);

        if (Environment.OSVersion.Version >= new Version(10, 0, 21996))
        {
            var micaEnabled = 0;
            Dwmapi.DwmSetWindowAttribute(hwnd, (uint)Dwmapi.WindowAttribute.MicaEffect, ref micaEnabled, Marshal.SizeOf(typeof(int)));
        }

        if (Environment.OSVersion.Version >= new Version(10, 0, 22523))
        {
            var backdropType = (int)Dwmapi.SystembackdropType.None;
            Dwmapi.DwmSetWindowAttribute(hwnd, (uint)Dwmapi.WindowAttribute.SystembackdropType, ref backdropType, Marshal.SizeOf(typeof(int)));
        }

        if (Environment.OSVersion.Version >= new Version(10, 0, 22000))
        {
            var captionColor = -1;
            Dwmapi.DwmSetWindowAttribute(hwnd, (uint)Dwmapi.WindowAttribute.CaptionColor, ref captionColor, Marshal.SizeOf(typeof(int)));
        }

        SetImmersiveDarkMode(hwnd, false);

        // Restore system rounded corners
        if (Environment.OSVersion.Version >= new Version(10, 0, 22000))
        {
            int cornerPreference = (int)Dwmapi.WindowCornerStyle.Round;
            Dwmapi.DwmSetWindowAttribute(hwnd, (uint)Dwmapi.WindowAttribute.WindowCornerPreference, ref cornerPreference, Marshal.SizeOf(typeof(int)));
        }
    }

    private static void SetImmersiveDarkMode(nint hwnd, bool enabled)
    {
        if (hwnd == IntPtr.Zero || Environment.OSVersion.Version < new Version(10, 0, 17763))
            return;

        var darkMode = enabled ? 1 : 0;
        var attribute = Environment.OSVersion.Version < new Version(10, 0, 18985)
            ? (uint)Dwmapi.WindowAttribute.UseImmersiveDarkModeOld
            : (uint)Dwmapi.WindowAttribute.UseImmersiveDarkMode;

        Dwmapi.DwmSetWindowAttribute(hwnd, attribute, ref darkMode, Marshal.SizeOf(typeof(int)));
    }

    private static void EnableDwmBlur(Window window, bool isDarkTheme, uint dwAttribute, int pvAttribute)
    {
        // Mica will handle the color
        window.Background = Brushes.Transparent;

        var hwnd = new WindowInteropHelper(window).EnsureHandleSafe();

        if (!window.AllowsTransparency && hwnd != IntPtr.Zero && HwndSource.FromHwnd(hwnd) is HwndSource hwndSource)
        {
            hwndSource.CompositionTarget.BackgroundColor = Colors.Transparent;
        }

        if (Environment.OSVersion.Version >= new Version(10, 0, 22000))
        {
            var captionColor = -2;
            Dwmapi.DwmSetWindowAttribute(hwnd, (uint)Dwmapi.WindowAttribute.CaptionColor, ref captionColor, Marshal.SizeOf(typeof(int)));
        }

        var isDarkThemeInt = isDarkTheme ? 1 : 0;
        Dwmapi.DwmSetWindowAttribute(hwnd, (uint)Dwmapi.WindowAttribute.UseImmersiveDarkMode, ref isDarkThemeInt, Marshal.SizeOf(typeof(int)));

        var margins = new Dwmapi.Margins(-1, -1, -1, -1);
        Dwmapi.DwmExtendFrameIntoClientArea(hwnd, ref margins);

        var val = pvAttribute;
        Dwmapi.DwmSetWindowAttribute(hwnd, dwAttribute, ref val, Marshal.SizeOf(typeof(int)));
    }

    public static void ShowWithoutTransition(this Window window)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandleSafe();
        var disabled = 1;
        Dwmapi.DwmSetWindowAttribute(hwnd, (uint)Dwmapi.WindowAttribute.TransitionsForceDisabled, ref disabled, Marshal.SizeOf(typeof(int)));
        window.Show();
        var enabled = 0;
        Dwmapi.DwmSetWindowAttribute(hwnd, (uint)Dwmapi.WindowAttribute.TransitionsForceDisabled, ref enabled, Marshal.SizeOf(typeof(int)));
    }

    public static void SetWindowCorner(Window window, Dwmapi.WindowCornerStyle style)
    {
        if (Environment.OSVersion.Version < new Version(10, 0, 22000))
            return;

        var hwnd = new WindowInteropHelper(window).EnsureHandleSafe();
        int cornerPreference = (int)style;
        Dwmapi.DwmSetWindowAttribute(hwnd, (uint)Dwmapi.WindowAttribute.WindowCornerPreference, ref cornerPreference, Marshal.SizeOf(typeof(int)));
    }

    /// <summary>
    /// v1.3.2: gives a layered window true rounded corners by clipping the
    /// HWND with a rounded region. DWM corner preference does not apply to
    /// layered windows, so this is the only way the WCA acrylic (which blurs
    /// the whole window rectangle) follows the Win11 corner radius.
    /// </summary>
    public static void SetRoundedWindowRegion(Window window, int radiusDip)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandleSafe();
        if (hwnd == IntPtr.Zero || !User32.GetWindowRect(hwnd, out var rect))
            return;

        var scale = User32.GetDpiForWindow(hwnd) / 96d;
        var w = rect.Right - rect.Left;
        var h = rect.Bottom - rect.Top;
        var r = Math.Max(1, (int)Math.Round(radiusDip * scale));
        var rgn = User32.CreateRoundRectRgn(0, 0, w + 1, h + 1, r * 2, r * 2);
        if (rgn != IntPtr.Zero)
            User32.SetWindowRgn(hwnd, rgn, true); // ownership passes to the OS
    }

    /// <summary>
    /// v1.3.2: removes the rounded region (maximized / fullscreen windows are
    /// square, and a stale region would keep the old size after a resize).
    /// </summary>
    public static void ClearWindowRegion(Window window)
    {
        var hwnd = new WindowInteropHelper(window).EnsureHandleSafe();
        if (hwnd != IntPtr.Zero)
            User32.SetWindowRgn(hwnd, IntPtr.Zero, true);
    }

    public static void EnableMicaBlur(Window window, bool isDarkTheme)
    {
        EnableDwmBlur(window, isDarkTheme, (uint)Dwmapi.WindowAttribute.MicaEffect, 1);
    }

    public static void EnableBackdropMicaBlur(Window window, bool isDarkTheme)
    {
        EnableDwmBlur(window, isDarkTheme, (uint)Dwmapi.WindowAttribute.SystembackdropType, (int)Dwmapi.SystembackdropType.Mica);
    }

    public static void EnableBackdropAcrylicBlur(Window window, bool isDarkTheme)
    {
        EnableDwmBlur(window, isDarkTheme, (uint)Dwmapi.WindowAttribute.SystembackdropType, (int)Dwmapi.SystembackdropType.Acrylic);
    }

    public static void EnableBackdropTabbedBlur(Window window, bool isDarkTheme)
    {
        EnableDwmBlur(window, isDarkTheme, (uint)Dwmapi.WindowAttribute.SystembackdropType, (int)Dwmapi.SystembackdropType.Tabbed);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct WindowCompositionAttributeData
    {
        public WindowCompositionAttribute Attribute;
        public nint Data;
        public int SizeOfData;
    }

    private enum AccentState
    {
        AccentDisabled = 0,
        AccentEnableGradient = 1,
        AccentEnableTransparentgradient = 2,
        AccentEnableBlurbehind = 3,
        AccentEnableAcrylicblurbehind = 4,
        AccentInvalidState = 5,
    }

    private static uint ToAbgr(Color color, double alphaScale)
    {
        return (uint)(color.R << 0 |
            color.G << 8 |
            color.B << 16 |
            (int)(color.A * alphaScale) << 24);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public AccentState AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public readonly int AnimationId;
    }
}
