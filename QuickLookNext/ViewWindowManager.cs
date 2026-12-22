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
using QuickLookNext.Helpers;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace QuickLookNext;

public class ViewWindowManager : IDisposable
{
    private static ViewWindowManager _instance;

    private string _invokedPath = string.Empty;
    private readonly LatestPreviewRequest _requests = new();
    private readonly PreviewSwitchCadence _switchCadence = new();
    private ViewerWindow _viewerWindow;

    // v5.6.2: which window gets warmed, and when the parked one is handed back -
    // see PreviewSession for the measurements behind this.
    private readonly PreviewSession _session = new();
    private readonly object _sessionTimerSync = new();
    private readonly List<DetachedPreviewSession> _detachedPreviews = [];

    // v6.5.1: the idle deadline is a threading timer, not a DispatcherTimer. A
    // DispatcherTimer at Background priority can remain queued indefinitely in a
    // tray-only process when WPF keeps producing higher-priority work. The old
    // timer also stopped permanently after one tick. This timer runs independently,
    // represents one fixed activity window at a time, and only marshals the final
    // decision to the UI thread.
    private Timer _sessionTimer;
    private long _sessionTimerGeneration;
    private string _releaseBlockerSummary;

    // A non-preview window may be open when a fixed low-memory window expires. Keep the
    // warm session alive and retry instead of ending it permanently; otherwise
    // closing that window later can never return the native preview footprint.
    private static readonly TimeSpan ReleaseRetryDelay = TimeSpan.FromSeconds(5);

    internal ViewWindowManager()
    {
        // Only a new fixed window starts the release timer. Opening or closing a
        // preview inside that window deliberately does not move its deadline.
        _session.ActivityChanged += (_, _) =>
        {
            _releaseBlockerSummary = null;
            ArmSessionTimer();
        };

        // An ordinary launch is already a warm session. Its first fixed window starts
        // immediately, even if the user does not preview a file first.
        if (Helpers.StartupWarmUp.IsEnabled)
            _session.Started();

        // A released tray process has no active session. Leave XAML, bindings and
        // window resources unloaded until a valid preview actually needs them.
        if (StartupWarmUp.IsColdIdle)
            return;

        // v3.40.0 used to build the window here, inside RunListener, so the first
        // preview of a session would never wait for it.
        // v6.1.1: measurement showed that construction is ~170 ms on its own and
        // was the whole remaining cold-start cost (plugins finish at ~66 ms, the
        // window at ~234 ms). Nothing can ask for a preview before the message
        // loop is running, so the window is built on the first Background turn
        // instead: the tray icon appears while the window is still being parsed,
        // and any preview requested before it exists builds it on demand through
        // EnsureViewerWindow - the same path a preview uses after a close.
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null)
        {
            InitNewViewerWindow();
            return;
        }

        dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            // The app can be asked to exit before this turn runs; building a
            // window after the dispatcher is gone would throw on shutdown.
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                return;

            EnsureViewerWindow();
            App.RecordStartupPhase("after-deferred-viewer-window");
        }));
    }

    // v6.1.1: the closed instance survives one Background turn before its rebuild;
    // callers must not treat it as the live preview window.
    internal ViewerWindow CurrentViewerWindow =>
        _viewerWindow is { IsClosedWindow: false } ? _viewerWindow : null;

    /// <summary>
    /// v5.6.9: the file being previewed, empty when nothing is. The mouse hook asks this instead of the
    /// preview window's visibility, because the parked warm window is always "visible" off-screen.
    /// </summary>
    internal string PreviewedPath => _invokedPath;

    /// <summary>
    /// v5.6.9: the preview window's handle for the mouse hook, or zero when the window has never been
    /// shown - a handle that does not exist cannot be under the cursor.
    /// </summary>
    internal nint PreviewWindowHandle =>
        ActiveDetachedPreview?.WindowHandle ??
        (_viewerWindow == null || _viewerWindow.IsClosedWindow
            ? IntPtr.Zero
            : new System.Windows.Interop.WindowInteropHelper(_viewerWindow).Handle);

    private ViewerWindow EnsureViewerWindow()
    {
        // v6.1.1: a closed window is rebuilt on the next Background turn (see the
        // Closed handler), so between the close and that turn the field still holds
        // the closed instance. Showing it again would throw.
        if (_viewerWindow == null || _viewerWindow.IsClosedWindow)
            InitNewViewerWindow();

        return _viewerWindow;
    }

    public void Dispose()
    {
        _requests.Invalidate();
        foreach (var preview in _detachedPreviews.ToArray())
            preview.Dispose();
        _detachedPreviews.Clear();

        StopFocusMonitor();
        StopSessionTimer();
    }

    public void RunAndClosePreview()
    {
        var detached = ActiveDetachedPreview;
        if (detached != null)
        {
            detached.RunAndClose();
            return;
        }

        if (string.IsNullOrEmpty(_invokedPath))
            return;

        var window = CurrentViewerWindow;
        if (window?.IsVisible != true)
            return;

        // if the current focus is in Desktop or explorer windows, just close the preview window and leave the task to System.
        var focus = NativeMethods.QuickLookNext.GetFocusedWindowType();
        if (focus != NativeMethods.QuickLookNext.FocusedWindowType.Invalid)
        {
            StopFocusMonitor();
            window.Close();
            return;
        }

        // if the focus is in the preview window, run it
        if (!WindowHelper.IsForegroundWindowBelongToSelf())
            return;

        StopFocusMonitor();
        window.RunAndClose();
    }

    public void ClosePreview()
    {
        if (CloseDetachedPreview())
            return;

        if (string.IsNullOrEmpty(_invokedPath))
            return;

        var window = CurrentViewerWindow;
        if (window?.IsVisible != true)
            return;

        StopFocusMonitor();
        _switchCadence.Reset();
        window.Close();
    }

    public void TogglePreview(string path = null, string options = null)
    {
        var fromShell = string.IsNullOrEmpty(path);
        if (fromShell)
            path = NativeMethods.QuickLookNext.GetCurrentSelection();

        if (!string.IsNullOrEmpty(options))
            InvokePreviewWithOption(path, options);
        else
        {
            // v1.2.36: the warm-shown preview window is always "visible";
            // decide open/close from the tracked preview state instead of
            // window visibility.
            var hasActivePreview = !string.IsNullOrEmpty(_invokedPath)
                && (string.IsNullOrEmpty(path) || path == _invokedPath);
            if (hasActivePreview)
                ClosePreview();
            else if (!string.IsNullOrEmpty(path))
                InvokePreviewCore(path, true, fromShell);
        }
    }

    private void RunFocusMonitor(string selection = null)
    {
        // v1.2.14 test hook: automated benches can disable the selection-follow
        // polling (it otherwise reacts to Explorer's current selection).
        if (App.DisableFocusMonitor)
            return;

        FocusMonitor.GetInstance().Start(selection);
    }

    private void StopFocusMonitor()
    {
        FocusMonitor.GetInstance().Stop();
    }

    internal void ForgetCurrentWindow()
    {
        StopFocusMonitor();

        EnsureViewerWindow().Pinned = true;

        InitNewViewerWindow();
    }

    public void SwitchPreview(string path = null)
    {
        var window = CurrentViewerWindow;
        if (window?.IsVisible != true)
            return;

        if (string.IsNullOrEmpty(path))
        {
            // The keyboard and the focus monitor both arrive here. Coalescing the read
            // keeps rapid arrow presses from blocking the UI thread and then replaying
            // a selection that has already moved on.
            if (FocusMonitor.GetInstance().RequestSelectionSwitch())
                return;

            path = NativeMethods.QuickLookNext.GetCurrentSelection();
        }

        if (string.IsNullOrEmpty(path))
            return;

        InvokePreview(path);
    }

    /// <summary>
    /// A side-button step already comes from a serialized navigator. It is a deliberate preview
    /// switch, so it keeps the direct path instead of joining the keyboard's settle window.
    /// </summary>
    internal void SwitchPreviewNow(string path)
    {
        if (string.IsNullOrEmpty(path))
            return;

        InvokePreviewCore(path, coalesceSelectionBurst: false);
    }

    public void InvokePreviewWithOption(string path = null, string options = null)
    {
        InvokePreview(path);

        if (string.IsNullOrWhiteSpace(options)) return;

        var cli = new CommandLineParser(options.Split(','));

        if (cli.Has("top"))
        {
            var window = EnsureViewerWindow();
            window.Topmost = true;
            window.buttonTop.Tag = "Top";
        }
        if (cli.Has("pin"))
        {
            EnsureViewerWindow().Pinned = true;
            ForgetCurrentWindow();
        }
    }

    public void InvokePreview(string path = null)
    {
        InvokePreviewCore(path, coalesceSelectionBurst: true);
    }

    private void InvokePreviewCore(string path, bool coalesceSelectionBurst, bool fromShell = false)
    {
        if (string.IsNullOrEmpty(path))
        {
            fromShell = true;
            path = NativeMethods.QuickLookNext.GetCurrentSelection();
        }

        if (string.IsNullOrEmpty(path))
            return;

        if (CurrentViewerWindow?.IsVisible == true && path == _invokedPath)
            return;

        var isDirectory = Directory.Exists(path);
        if (!isDirectory && !File.Exists(path))
            if (!path.StartsWith("::")) // CLSID
                return;

        // Check extension filtering before proceeding (skip for directories)
        if (!isDirectory && !ExtensionFilterHelper.IsExtensionAllowed(path))
            return;

        // v6.1.1: a real preview is the work that matters; the background warm-up
        // must not queue a panel build in front of it (see PreviewWarmUp).
        Helpers.PreviewIdle.Shared.PreviewRequested();
        Helpers.PreviewWarmUp.NotePreviewRequested();
        App.RecordPreviewPhase("request", path);

        // Only a cold first request has no window and no switch delay. Begin the
        // cancellable scan now, then build XAML on this dispatcher in parallel.
        var cold = StartupWarmUp.IsColdIdle && CurrentViewerWindow == null;
        var request = cold ? _requests.Begin() : default;
        var earlyMatch = cold
            ? PluginManager.GetInstance().FindMatchAsync(path, request, overlapWindowCreation: true)
            : null;
        var window = EnsureViewerWindow();
        var switching = window.IsVisible && !string.IsNullOrEmpty(_invokedPath);
        var settleDelayMs = switching && coalesceSelectionBurst
            ? _switchCadence.GetDelayMs(Environment.TickCount64, window.HasReadyPreview(_invokedPath))
            : 0;
        if (switching)
            window.QuiescePreview();

        _invokedPath = path;
        if (!cold)
            request = _requests.Begin();

        RunFocusMonitor(fromShell ? path : null);

        // v3.31.0: matching can mean loading plugin assemblies (the first
        // preview of a format handled by a rarely-used built-in). FindMatchAsync
        // moves that work to the thread pool; the common case still completes
        // synchronously, so nothing about a normal preview changes.
        _ = BeginShowAsync(path, request, settleDelayMs, earlyMatch);
    }

    /// <summary>
    /// v3.31.0: resolves the plugin for <paramref name="path"/> and shows the
    /// preview. A request that was superseded while the plugin search ran is
    /// dropped, and a failing search is reported like a failing plugin.
    /// </summary>
    private async Task BeginShowAsync(string path, CancellationToken request, int settleDelayMs = 0,
        Task<IViewer> earlyMatch = null)
    {
        IViewer matchedPlugin;
        try
        {
            if (settleDelayMs > 0)
                await Task.Delay(settleDelayMs, request).ConfigureAwait(true);

            matchedPlugin = await (earlyMatch ?? PluginManager.GetInstance().FindMatchAsync(path, request))
                .ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            return;
        }
        catch (Exception e)
        {
            ProcessHelper.WriteLog(e.ToString());
            CurrentPluginFailed(path, ExceptionDispatchInfo.Capture(e), request);
            return;
        }

        // A newer preview request (or a close) superseded this one while the
        // search was running on the thread pool.
        if (!_requests.IsCurrent(request) || _invokedPath != path)
            return;

        App.RecordPreviewPhase("matched", path);
        try
        {
            BeginShowNewWindow(path, matchedPlugin, request);
        }
        catch (Exception e)
        {
            // BeginShowAsync is fire-and-forget. An exception from Show (a broken
            // template, a compositor failure) used to escape the task and surface
            // later as an unobserved exception on the finalizer thread. Treat it
            // like a plugin failure so the fallback path can recover, and never
            // let the second failure escape either.
            ProcessHelper.WriteLog(e.ToString());
            try
            {
                CurrentPluginFailed(path, ExceptionDispatchInfo.Capture(e), request);
            }
            catch (Exception fallback)
            {
                ProcessHelper.WriteLog(fallback.ToString());
            }
        }
    }

    public void InvokePluginPreview(string plugin, string path = null)
    {
        if (string.IsNullOrEmpty(path))
            path = _invokedPath;

        if (string.IsNullOrEmpty(path))
            return;

        var isDirectory = Directory.Exists(path);
        if (!isDirectory && !File.Exists(path))
            return;

        // Check extension filtering before proceeding (skip for directories)
        if (!isDirectory && !ExtensionFilterHelper.IsExtensionAllowed(path))
            return;

        Helpers.PreviewWarmUp.NotePreviewRequested();

        RunFocusMonitor();

        var pluginManager = PluginManager.GetInstance();
        pluginManager.EnsureLoaded();

        var matchedPlugin = pluginManager.GetLoadedPluginsSnapshot().FirstOrDefault(p =>
            p.GetType().Assembly.GetName().Name == plugin);

        // v3.4.0: rare built-ins (e.g. MediaInfoViewer) are lazy-loaded; a
        // More-menu action can still target them by assembly name.
        matchedPlugin ??= pluginManager.LoadPluginByName(plugin);

        if (matchedPlugin != null)
        {
            pluginManager.EnsurePluginReady(matchedPlugin);
            EnsureViewerWindow().QuiescePreview();
            _invokedPath = path;
            var request = _requests.Begin();
            BeginShowNewWindow(path, matchedPlugin, request);
        }
    }

    /// <summary>
    /// Creates a session that renders a normal plugin inside another panel.
    /// ArchiveViewer uses this to preview extracted entries without opening a
    /// second preview window.
    /// </summary>
    public IEmbeddedPreviewSession CreateEmbeddedPreview(string path, object source = null)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            return null;

        return new EmbeddedPreviewSession(path, source);
    }

    /// <summary>
    /// Creates a complete preview window beside the current one. ArchiveViewer
    /// uses this for extracted entries so the nested preview keeps the normal
    /// WCA backdrop, content sizing and window controls.
    /// </summary>
    public IDetachedPreviewSession CreateDetachedPreview(object owner, object source = null)
    {
        if (owner is not System.Windows.Window ownerWindow)
            return null;

        var session = new DetachedPreviewSession(ownerWindow, source, this);
        _detachedPreviews.Add(session);
        return session;
    }

    internal void UnregisterDetachedPreview(DetachedPreviewSession session)
    {
        _detachedPreviews.Remove(session);
    }

    private DetachedPreviewSession ActiveDetachedPreview =>
        _detachedPreviews.LastOrDefault(preview => preview.IsVisible);

    private bool CloseDetachedPreview()
    {
        var preview = ActiveDetachedPreview;
        if (preview == null)
            return false;

        preview.Close();
        return true;
    }

    public void ReloadPreview()
    {
        var detached = ActiveDetachedPreview;
        if (detached != null)
        {
            Helpers.PreviewWarmUp.NotePreviewRequested();
            _ = detached.ReloadAsync();
            return;
        }

        var window = CurrentViewerWindow;
        if (window?.IsVisible != true || string.IsNullOrEmpty(_invokedPath))
            return;

        Helpers.PreviewWarmUp.NotePreviewRequested();

        window.QuiescePreview();
        var request = _requests.Begin();
        _ = BeginShowAsync(_invokedPath, request);
    }

    public void ToggleFullscreen()
    {
        var detached = ActiveDetachedPreview;
        if (detached != null)
        {
            detached.ToggleFullscreen();
            return;
        }

        var window = CurrentViewerWindow;
        if (window?.IsVisible != true)
            return;

        window.ToggleFullscreen();
    }

    private void BeginShowNewWindow(string path, IViewer matchedPlugin, CancellationToken request)
    {
        if (!_requests.IsCurrent(request) || _invokedPath != path)
            return;

        // This is the last authoritative "show" point, including the default-plugin
        // fallback after a failure. Keep the toggle state true even if parking the
        // failed preview cleared it a moment ago.
        _invokedPath = path;
        App.RecordPreviewPhase("show", path);

        if (App.IsMemoryDiagnosticsEnabled)
            Helpers.MemoryDiagnostics.Snapshot("preview-open");

        // A preview in the cold-idle process is the signal to leave that state. This lets
        // the family warm-up run now and the next rebuilt window be warmed normally.
        if (Helpers.StartupWarmUp.IsColdIdle)
        {
            Helpers.StartupWarmUp.SetColdIdle(false);
            (App.Current as App)?.ScheduleMessageBoxPatch();
            ProcessHelper.WriteLog("Low memory mode: preview started a new warm session");
        }

        // v5.6.2: from here on the low memory mode keeps a warm window around, so a
        // folder full of files previews at the same speed as the normal mode does.
        _session.Opened();

        // v5.8.0: the family warm-up follows the session the same way the window warm-up
        // does. The normal mode has already prepared the families while nobody was
        // waiting (this call is then a no-op); the low memory mode deliberately prepares
        // nothing while idle and starts here instead, on the first preview of the
        // session, so the next file - of any kind - does not pay the one-time cost.
        Helpers.PreviewWarmUp.Start(afterFirstPreview: true);

        // A failed preview fallback parks and clears the focus monitor before it asks
        // for the default plugin; make sure the replacement preview follows selection again.
        RunFocusMonitor();

        EnsureViewerWindow().UnloadPlugin();

        PreviewWarmUp.NoteFamily(matchedPlugin.GetType().Assembly.GetName().Name);
        _viewerWindow.BeginShow(matchedPlugin, path,
            (failedPath, exception) => CurrentPluginFailed(failedPath, exception, request));
    }

    private void CurrentPluginFailed(string path, ExceptionDispatchInfo e, CancellationToken request)
    {
        if (!_requests.IsCurrent(request) || _invokedPath != path)
            return;

        var plugin = _viewerWindow.Plugin?.GetType();

        _viewerWindow.Close();

        TrayIconManager.ShowNotification($"Failed to preview {Path.GetFileName(path)}",
            "Consider reporting this incident to QuickLookNext’s author.", true);

        Debug.WriteLine(e.SourceException.ToString());

        ProcessHelper.WriteLog(e.SourceException.ToString());

        if (plugin != PluginManager.GetInstance().DefaultPlugin.GetType())
        {
            _invokedPath = path;
            BeginShowNewWindow(path, PluginManager.GetInstance().DefaultPlugin, _requests.Begin());
        }
        else
            e.Throw();
    }

private void InitNewViewerWindow()
{
    App.RecordStartupPhase("before-viewer-window-ctor");
    _viewerWindow = new ViewerWindow();
    App.RecordStartupPhase("after-viewer-window-ctor");
    _viewerWindow.Closed += (sender, e) =>
        {
            if (ProcessHelper.IsShuttingDown())
                return;
            if (sender is not ViewerWindow w)
                return;
            // Only skip if the window was already forgotten by ForgetCurrentWindow,
            // which sets Pinned=true AND replaces _viewerWindow with a new instance.
            if (w.Pinned && _viewerWindow != w)
                return;
        // v1.2.36: the warm-shown preview window is always "visible", so the
        // toggle state must be tracked via _invokedPath; reset it when the
        // window closes so the next Space reopens the preview instead of
        // "closing" the off-screen warm window again.
        _requests.Invalidate();
        _invokedPath = string.Empty;
        StopFocusMonitor();

        // v6.1.1: rebuilding here cost ~120 ms of UI thread inside the close, right
        // after Esc. The next window is built on the next Background turn instead;
        // a Space pressed before that builds it through EnsureViewerWindow.
        var closedWindow = w;
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            InitNewViewerWindow();
            return;
        }

        dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
        {
            if (dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
                return;

            // A preview already asked for a window in the meantime.
            if (!ReferenceEquals(_viewerWindow, closedWindow))
                return;

            InitNewViewerWindow();
        }));
        };

    // v1.2.36: warm up the first Show during startup idle, off-screen, so the
    // first preview appears instantly instead of waiting ~200 ms.
    // v6.5.0: every ordinary launch is a warm session, so the window is prepared before
    // the first preview. The only cold process is the one deliberately started after an
    // idle release; its next preview starts a fresh session.
    if (_session.ShouldWarm(Helpers.StartupWarmUp.IsLowMemoryMode))
        _viewerWindow.WarmUp();
    App.RecordStartupPhase("after-viewer-window-warmup");

}

    /// <summary>
    /// Starts one fixed low-memory window. Previews inside the window only mark it as
    /// active; they do not call this method or move its deadline.
    /// </summary>
    private void ArmSessionTimer(TimeSpan? dueTime = null)
    {
        Timer previous;
        System.Threading.Timer next = null;
        long generation;
        int seconds;

        lock (_sessionTimerSync)
        {
            generation = ++_sessionTimerGeneration;
            previous = _sessionTimer;
            _sessionTimer = null;

            // Off and "never" keep their warm process until it exits or is restarted.
            if (!Helpers.StartupWarmUp.IsLowMemoryMode || !_session.IsActive)
            {
                previous?.Dispose();
                return;
            }

            // v5.6.3: the wait is the user's choice (tray menu -> Low memory mode);
            // 0 means they never want the release.
            seconds = Helpers.LowMemoryMode.Seconds;
            if (seconds <= 0)
            {
                previous?.Dispose();
                return;
            }

            next = new System.Threading.Timer(
                _ => QueueSessionIdle(generation),
                null,
                dueTime ?? TimeSpan.FromSeconds(seconds),
                Timeout.InfiniteTimeSpan);
            _sessionTimer = next;
        }

        previous?.Dispose();
    }

    private void QueueSessionIdle(long generation)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
            return;

        try
        {
            dispatcher.BeginInvoke(
                DispatcherPriority.Normal,
                new Action(() => OnSessionIdle(generation)));
        }
        catch (InvalidOperationException)
        {
            // The application can finish shutting down between the checks above
            // and BeginInvoke; there is nothing to release in that case.
        }
        catch (TaskCanceledException)
        {
            // The dispatcher shut down while the callback was being queued.
        }
    }

    private void OnSessionIdle(long generation)
    {
        lock (_sessionTimerSync)
        {
            // A new fixed window or setting change superseded this timer.
            if (generation != _sessionTimerGeneration)
                return;

            var timer = _sessionTimer;
            _sessionTimer = null;
            timer?.Dispose();
        }

        var lowMemoryMode = Helpers.StartupWarmUp.IsLowMemoryMode;
        var previewOpen = !string.IsNullOrEmpty(_invokedPath);
        var timeoutSeconds = Helpers.LowMemoryMode.Seconds;
        var completion = _session.CompleteWindow(lowMemoryMode, previewOpen);

        if (completion == PreviewSession.WindowResult.Inactive)
            return;

        if (completion == PreviewSession.WindowResult.KeepWarm)
        {
            ProcessHelper.WriteLog(
                $"Low memory mode: preview activity found in the {timeoutSeconds}s window; " +
                $"keeping warm for another full window");
            ArmSessionTimer();
            return;
        }

        ProcessHelper.WriteLog(
            $"Low memory mode: no preview during the complete {timeoutSeconds}s window; " +
            $"releasing the warm footprint");

        // v5.6.3: in-process there is nothing left to give back - the managed heap is
        // ~9 MB after a preview while the private bytes sit ~80 MB above the baseline,
        // because the preview loaded native modules that cannot be unloaded while the
        // process lives (ImageMagick ~23 MB, the GPU driver's shader compiler ~74 MB).
        // Starting over is what actually returns the memory, so that is the release.
        if (CanReleaseByRestarting(out var blockerSummary))
        {
            _releaseBlockerSummary = null;
            _session.End();
            ProcessHelper.WriteLog(
                "Low memory mode: restarting to release the preview footprint");
            if (TrayIconManager.GetInstance().Restart(
                    args: "/autorun /lowmem-idle", forced: true))
                return;

            // A failed launch must not leave the process without a timer. Keep
            // the session alive and try again after the configured wait.
            ProcessHelper.WriteLog("Low memory mode: restart could not be started; timer re-armed");
            _session.Started();
            return;
        }

        // A panel or dialog is on screen. Do not end the session: the process still owns
        // warm/native memory, and ending the session here used to cancel every future
        // release attempt. Retry until the other windows close, then restart and return
        // the full footprint.
        if (_session.ShouldRetryBlockedRelease(lowMemoryMode, previewOpen))
        {
            if (!string.Equals(_releaseBlockerSummary, blockerSummary, StringComparison.Ordinal))
            {
                ProcessHelper.WriteLog(
                    $"Low memory mode: release waiting for open window(s): {blockerSummary}; " +
                    $"retrying every {ReleaseRetryDelay.TotalSeconds:0}s");
                _releaseBlockerSummary = blockerSummary;
            }

            ArmSessionTimer(ReleaseRetryDelay);
        }
    }

    private void StopSessionTimer()
    {
        Timer timer;
        lock (_sessionTimerSync)
        {
            _sessionTimerGeneration++;
            timer = _sessionTimer;
            _sessionTimer = null;
        }
        timer?.Dispose();
    }

    /// <summary>
    /// v5.6.3: a restart is silent and quick, but it must never interrupt something the
    /// user is looking at. The parked preview window and explicitly marked internal
    /// hosts are ours and are ignored; anything else on screen (tray menu, plugin
    /// manager, a dialog, the update progress panel) means "not now".
    /// </summary>
    private static bool CanReleaseByRestarting(out string blockerSummary)
    {
        var application = System.Windows.Application.Current;
        if (application is null)
        {
            blockerSummary = "application unavailable";
            return false;
        }

        blockerSummary = string.Join(", ", application.Windows
            .Cast<System.Windows.Window>()
            .Where(window =>
                window is not ViewerWindow &&
                window.IsVisible &&
                !WindowHelper.GetIsInternalHost(window))
            .Select(window =>
                $"{window.GetType().Name}(title='{window.Title}', state={window.WindowState})"));

        return string.IsNullOrEmpty(blockerSummary);
    }

    /// <summary>Starts a fresh fixed window after the user changes the low-memory wait.</summary>
    internal void RefreshSessionTimer() => ArmSessionTimer();

    public static ViewWindowManager GetInstance()
    {
        return _instance ??= new ViewWindowManager();
    }
}
