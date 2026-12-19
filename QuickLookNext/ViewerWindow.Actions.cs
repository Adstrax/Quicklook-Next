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
    private bool _previewLease;
    internal void Run()
    {
        if (string.IsNullOrEmpty(_path))
            return;

        try
        {
            using var _ = Process.Start(new ProcessStartInfo(_path)
            {
                WorkingDirectory = Path.GetDirectoryName(_path)
            });
        }
        catch (Exception e)
        {
            Debug.WriteLine(e.Message);
        }
    }

    internal void RunAndClose()
    {
        Run();
        Close();
    }

    internal void ToggleFullscreen()
    {
        if (_isFullscreen)
        {
            // Exit fullscreen
            _isFullscreen = false;

            // Restore window properties
            WindowStyle = _preFullscreenWindowStyle;
            ResizeMode = _preFullscreenResizeMode;

            // Restore position and size
            Left = _preFullscreenBounds.Left;
            Top = _preFullscreenBounds.Top;
            Width = _preFullscreenBounds.Width;
            Height = _preFullscreenBounds.Height;

            // Restore window state last to avoid flicker
            WindowState = _preFullscreenWindowState;

            // Restore caption height and resize border thickness saved before fullscreen
            var chrome = WindowChrome.GetWindowChrome(this);
            if (chrome != null)
            {
                chrome.CaptionHeight = _preFullscreenCaptionHeight;
                chrome.ResizeBorderThickness = _preFullscreenResizeBorderThickness;
            }

            // Restore rounded corners on Windows 11
            WindowHelper.SetWindowCorner(this, Dwmapi.WindowCornerStyle.Round);
            ApplyLayeredWindowRegion();
        }
        else
        {
            // Enter fullscreen
            _isFullscreen = true;

            // Save current window properties before any changes
            _preFullscreenWindowState = WindowState;
            _preFullscreenWindowStyle = WindowStyle;
            _preFullscreenResizeMode = ResizeMode;

            // Get current bounds (account for maximized state)
            if (WindowState == WindowState.Maximized)
            {
                _preFullscreenBounds = RestoreBounds;
            }
            else
            {
                _preFullscreenBounds = new Rect(Left, Top, Width, Height);
            }

            // Get the screen bounds where the window is currently located
            var screenBounds = WindowHelper.GetMonitorBoundsFromWindowInPixel(
                new WindowInteropHelper(this).Handle);

            // Get DPI scale factor for proper coordinate conversion
            // scale.Horizontal and scale.Vertical contain the DPI scaling ratios (e.g., 1.5 for 150%)
            var scale = DisplayDeviceHelper.GetScaleFactorFromWindow(this);

            // Set to normal state first to allow manual positioning
            WindowState = WindowState.Normal;

            // Save and remove caption height and resize border so title area is not draggable and window is not resizable in fullscreen
            var chrome = WindowChrome.GetWindowChrome(this);
            if (chrome != null)
            {
                _preFullscreenCaptionHeight = chrome.CaptionHeight;
                _preFullscreenResizeBorderThickness = chrome.ResizeBorderThickness;
                chrome.CaptionHeight = 0d;
                chrome.ResizeBorderThickness = new Thickness(0d);
            }

            // Hide window chrome for true fullscreen
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;

            // Convert screen bounds from physical pixels to DIPs for WPF
            var dipWidth = screenBounds.Width / scale.Horizontal;
            var dipHeight = screenBounds.Height / scale.Vertical;

            // Use MoveWindow to set position and size with proper DPI handling
            this.MoveWindow(screenBounds.Left, screenBounds.Top, dipWidth, dipHeight);

            // Remove rounded corners on Windows 11 for true fullscreen
            WindowHelper.SetWindowCorner(this, Dwmapi.WindowCornerStyle.DoNotRound);
            // Layered window: the rounded region would clip the fullscreen
            // surface, so drop it for the duration of fullscreen.
            WindowHelper.ClearWindowRegion(this);
        }
    }

    internal void UnloadPlugin()
    {
        QuiescePreview();
        StopBusyIndicatorDelay();

        // The focused element will not processed by GC: https://stackoverflow.com/questions/30848939/memory-leak-due-to-window-efectivevalues-retention
        FocusManager.SetFocusedElement(this, null);
        Keyboard.DefaultRestoreFocusMode =
            RestoreFocusMode.None; // WPF will put the focused item into a "_restoreFocus" list ... omg
        Keyboard.ClearFocus();

        _canOldPluginResize = ContextObject.CanResize;

        // v1.2.14: keep the old content fully rendered until the next preview's
        // content takes over. Cleanup is deferred when this plugin's content is
        // on screen; a plugin that never got shown (superseded while loading)
        // can be disposed right away.
        if (_contentPlugin != null && ReferenceEquals(_contentPlugin, Plugin))
        {
            _pendingPluginCleanup = Plugin;
            _staleViewerContent = ContextObject.ViewerContent;
        }
        else
        {
            try
            {
                Plugin?.Cleanup();
            }
            catch (Exception e)
            {
                Debug.WriteLine(e);
            }
        }

        // The old plugin may still finish work in the background. Cut its context off before
        // the next preview starts so those continuations cannot change the window.
        _contextLease.Detach();

        if (_autoReloadWatcher != null)
        {
            _autoReloadWatcher.EnableRaisingEvents = false;
            _autoReloadWatcher.Dispose();
            _autoReloadWatcher = null;
        }

        Plugin = null;

        _path = string.Empty;
    }

    /// <summary>
    /// Stops work owned by the preview that is being replaced while keeping its last visible
    /// frame on screen. This runs as soon as a switch is requested, before plugin matching and
    /// Prepare, instead of waiting for the next preview to finish loading.
    /// </summary>
    internal void QuiescePreview()
    {
        // Retire posted View calls before waiting for the next plugin to load.
        _showGate.Invalidate();
        var plugin = Plugin;
        if (plugin == null)
            return;

        try
        {
            _quiesceGate.TryQuiesce(plugin);
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            ProcessHelper.WriteLog($"Preview quiesce failed: {e}");
        }
    }

    internal void BeginShow(IViewer matchedPlugin, string path,
        Action<string, ExceptionDispatchInfo> exceptionHandler)
    {
        App.RecordPreviewPhase("begin-show", path);
        if (!_previewLease)
        {
            Helpers.PreviewIdle.Shared.Open();
            _previewLease = true;
        }
        var showVersion = _showGate.Begin();
        _path = path;
        Plugin = matchedPlugin;
        _quiesceGate.Reset();

        ReplaceContextObject();
        // Each file starts from the monitor centre. Keep this policy through
        // deferred sizing until the user moves or resizes this preview.
        ContextObject.CenterPreviewOnMonitor = !Pinned;
        App.RecordPreviewPhase("context-replaced", path);

        // v5.0.10 (#827): hand the plugin the monitor this preview is going to
        // be shown on, so that the size it asks for and the screen the window is
        // placed on are the same one - the mismatch between the two is what made
        // a large landscape image open several monitors wide on mixed-DPI setups.
        // A live lookup is used rather than a cached one: this runs on every
        // preview, right before the first placement and before Prepare below.
        ContextObject.HostDesktopSize = DesktopSizeForNextPlacement();
        App.RecordPreviewPhase("desktop-size", path);

        // v1.2.14: keep the previous content visible until the new one takes
        // over (avoids the blank gray window during switches); _staleViewerContent
        // is cleared by the ViewerContent change handler at the swap.
        if (_staleViewerContent != null)
        {
            _restoringStaleContent = true;
            try
            {
                ContextObject.ViewerContent = _staleViewerContent;
            }
            finally
            {
                _restoringStaleContent = false;
            }
        }

        // Assign monitor color profile
        ContextObject.ColorProfileName = DisplayDeviceHelper.GetMonitorColorProfileFromWindow(this);
        App.RecordPreviewPhase("color-profile", path);

        // Load the preview surface off-screen first. It is moved on-screen as soon as a plugin has
        // measured the content, so the placeholder 800x600 window is never exposed and the final
        // content does not have to wait for its first rendered frame.
        if (!IsVisible)
            WarmUp();

        if (_warmShown)
        {
            _warmWindowAwaitingReveal = true;
        }

        App.RecordPreviewPhase("positioned", path);

        // v3.0.1: raise the preview above other windows on every open or
        // switch. The 1.2.36 off-screen warm-up makes IsVisible true before
        // the first real preview, so the old `if (!IsVisible)` guard skipped
        // BringToFront and the preview could open behind other windows.
        Dispatcher.BeginInvoke(new Action(() =>
        {
            this.BringToFront(Topmost);
            if (SettingHelper.Get("FocusWindowOnOpen", false))
                Activate();
        }), DispatcherPriority.Render);

        // Get the content size (and do any slow prepare work).
        App.RecordPreviewPhase("prepare-enter", path);
        try
        {
        Plugin.Prepare(path, ContextObject);
        }
        catch (Exception e)
        {
            exceptionHandler(path, ExceptionDispatchInfo.Capture(e));
            return;
        }

        App.RecordPreviewPhase("prepared", path);

        // Most plugins know their exact preview size after Prepare. Reveal at that size before View
        // starts doing slower decode/parse work. PDF deliberately keeps the host default until its
        // document parser supplies the page size through ApplyPreferredSizeNow.
        if (_warmWindowAwaitingReveal &&
            (_customWindowSize != Size.Empty ||
             ContextObject.PreferredSize != QuickLook.Common.Plugin.ContextObject.DefaultPreviewSize))
            RevealWarmWindow();

        if (ContextObject.IsBlocked)
        {
            ContextObject.ViewerContent = new System.Windows.Controls.TextBlock
            {
                Text = TranslationHelper.Get("MW_FileBlocked", failsafe: "This file type is blocked."),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                FontSize = 14,
            };
            ContextObject.IsBusy = false;
            return;
        }

        // v3.22.0: the "Open / Open with" tooltip and share-button visibility
        // come from the shell-association lookup (AssocQueryString /
        // FileVersionInfo), which can take a few milliseconds on a cold
        // registry/disk cache. Defer it to Background priority so it never
        // delays the spinner / first content frame; the click handlers still
        // resolve the association themselves, so the buttons stay fully
        // usable while the hint updates.
        Dispatcher.BeginInvoke(() =>
        {
            if (IsVisible && _path == path)
                SetOpenWithButtonAndPath();
        }, DispatcherPriority.Background);

        // Show the spinner only for plugins that did not opt out (images and
        // videos set ShowBusyIndicator=false in Prepare to avoid the spinner).
        ContextObject.ShowBusyIndicator &= _staleViewerContent == null;
        ContextObject.IsBusy = true;

        var newSize = ComputeWindowSize(clampToDesktop: true);

        // v1.2.14: when switching to an image, keep the window (and the old
        // image) at its current size until the new first frame is decoded -
        // resizing early re-fits the old image into the new aspect ratio and
        // shows gray letterbox bands during the load.
        var deferResize = ContextObject.DeferResizeUntilReady && _staleViewerContent != null;
        if (!deferResize)
        {
            PositionWindow(newSize);
            ContextObject.DeferResizeUntilReady = false;
        }

        // v1.2.14: re-apply the backdrop so a change made from the tray menu
        // takes effect on the current preview (the setting is read here, not
        // cached at startup). The key includes the theme, which Prepare may
        // have changed for this preview.
        ApplyWindowBackgroundEffects();

        // v1.3.5: hidden test hook (/test-preview-diag) - write the backdrop
        // render path so automated checks can assert acrylic is really on.
        if (App.IsPreviewDiagEnabled)
        {
            try
            {
                var diagDir = App.SmokeDir;
                Directory.CreateDirectory(diagDir);
                File.WriteAllText(Path.Combine(diagDir, "preview-backdrop.txt"), DiagnoseBackdrop());
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex.Message);
            }
        }

        if (_autoReload && File.Exists(path))
        {
            _autoReloadWatcher?.Dispose();
            _autoReloadWatcher = new FileSystemWatcher(Path.GetDirectoryName(path), Path.GetFileName(path))
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            _autoReloadWatcher.Changed += (_, _) =>
                // Executed asynchronously to avoid deadlock
                Dispatcher.BeginInvoke(() => ViewWindowManager.GetInstance().ReloadPreview());
            _autoReloadWatcher.EnableRaisingEvents = true;
        }

        // Load plugin, do not block UI
        Dispatcher.BeginInvoke(() =>
        {
            try
            {
                // Avoid main thread scheduling lag
                if (!_showGate.IsCurrent(showVersion) ||
                    !ReferenceEquals(Plugin, matchedPlugin) ||
                    !string.Equals(_path, path, StringComparison.Ordinal))
                    return;

                App.RecordPreviewPhase("view-enter", path);
                matchedPlugin.View(path, ContextObject);
                App.RecordPreviewPhase("view-done", path);

                // Initialize the more menu
                ClearMoreMenuEntries();
                var pluginManager = PluginManager.GetInstance();
                pluginManager.EnsureLoaded();
                foreach (var plugin in
                    pluginManager.GetLoadedPluginsSnapshot()
                        .GroupBy(x => x.ToString()).Select(g => g.First()) // DistinctBy plugin name
                        .OrderBy(p => p.Priority)) // OrderBy plugin priority
                {
                    if (plugin.ToString() == Plugin.ToString())
                    {
                        if (Plugin is IMoreMenu moreMenu && moreMenu.MenuItems is not null)
                        {
                            AddPluginMoreMenu(moreMenu.MenuItems);
                        }
                        continue;
                    }
                    else
                    {
                        if (plugin is IMoreMenuExtended moreMenu && moreMenu.MenuItems is not null)
                        {
                            AddPluginMoreMenu(moreMenu.MenuItems);
                        }
                    }
                }
            }
            catch (Exception e)
            {
                exceptionHandler(path, ExceptionDispatchInfo.Capture(e));
            }
        }, DispatcherPriority.Input);
    }

    private void SetOpenWithButtonAndPath()
    {
        // Open icon
        if (Directory.Exists(_path))
        {
            buttonOpen.ToolTip = string.Format(TranslationHelper.Get("MW_BrowseFolder"), Path.GetFileName(_path));
            return;
        }

        var isExe = FileHelper.IsExecutable(_path, out var appFriendlyName);
        if (isExe)
        {
            buttonOpen.ToolTip = string.Format(TranslationHelper.Get("MW_Run"), appFriendlyName);
            return;
        }

        // Not an exe
        var found = FileHelper.GetAssocApplication(_path, out appFriendlyName);
        if (found)
        {
            buttonOpen.ToolTip = string.Format(TranslationHelper.Get("MW_OpenWith"), appFriendlyName);
            return;
        }

        // Assoc not found
        buttonOpen.ToolTip = string.Format(TranslationHelper.Get("MW_Open"), Path.GetFileName(_path));
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        UnloadPlugin();

        // v1.2.14: no new preview will take over, so dispose the deferred
        // plugin now (its content was kept on screen until the window closes).
        if (_pendingPluginCleanup != null)
        {
            try
            {
                _pendingPluginCleanup.Cleanup();
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }

            _pendingPluginCleanup = null;
            _staleViewerContent = null;
        }

        base.OnClosing(e);

        if (App.IsMemoryDiagnosticsEnabled)
            Helpers.MemoryDiagnostics.Snapshot("preview-closed");

        if (!Helpers.LowMemoryMode.WillReleaseMemory)
            ProcessHelper.PerformAggressiveGC();
    }
}
