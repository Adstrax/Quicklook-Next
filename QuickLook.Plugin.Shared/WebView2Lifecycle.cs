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

using Microsoft.Web.WebView2.Wpf;
using QuickLook.Common.Helpers;
using QuickLook.Plugin.Shared.NativeMethods;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;

namespace QuickLook.Plugin.Shared;

/// <summary>
/// v3.29.0: stops the WebView2 (Chromium) process group from lingering after
/// the last web-based preview closes. Panels register their WebView2 control
/// on creation and unregister on dispose; once no control is active, an idle
/// timer (<c>WebView2IdleTimeoutSeconds</c>, default 300, 0 disables) closes
/// pooled controls on their dispatcher. Forced recovery is reserved for failed initialization.
/// </summary>
public static class WebView2Lifecycle
{
    static WebView2Lifecycle()
    {
        // v3.40.0: close WebView2 on the way out. A process that disappears while
        // Chromium is still running leaves singleton lock markers in the profile,
        // and those are what used to force the profile to be rotated.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => ShutdownAll();
    }

    private static readonly object Sync = new();
    private static readonly HashSet<WebView2> Active = [];

    private static Timer _idleTimer;
    private static long _idleGeneration;

    public static int ActiveCount
    {
        get
        {
            lock (Sync)
                return Active.Count;
        }
    }

    /// <summary>
    /// v3.36.0: recovery for a controller that refuses to initialize.
    /// <para>
    /// A session that was killed while Chromium was running can leave state behind
    /// that makes <c>CoreWebView2Environment.CreateCoreWebView2ControllerAsync</c>
    /// fail with 0x8007139F ("the group or resource is not in the correct state"),
    /// which showed up as a blank font/markdown preview that stalled for the whole
    /// 1.5 s font timeout. Reaping our own WebView2 process group (and dropping
    /// pooled controls first) makes the next attempt start from a clean browser.
    /// </para>
    /// <para>
    /// v3.40.0: the recovery is staged so that it never costs a profile directory
    /// unless there is no other way - the first retry repairs the lock markers of the
    /// profile in use, the second rebuilds it in place, and only a failure after
    /// that moves to another folder.
    /// </para>
    /// </summary>
    /// <param name="attempt">The attempt that just failed, 1-based.</param>
    public static void RecoverFromFailedInitialization(int attempt = 1)
    {
        // Do not tear down a browser still serving a pinned preview.
        if (ActiveCount > 1)
            return;

        // The environment points at the browser/profile that just failed.
        // The retry below must create a new one rather than await the faulted
        // task or reuse a process that is being reaped.
        WebView2EnvironmentCache.Forget();

        try
        {
            WebView2ControlPool.ClearIdle();
        }
        catch
        {
            // best effort
        }

        try
        {
            ReapBrowserProcesses();
        }
        catch
        {
            // best effort
        }

        var profile = WebView2EnvironmentProvider.CurrentProfileFolder;

        // v3.40.0: the usual cause is a stale Chromium lock left behind by a session
        // that was killed; dropping those markers brings the same profile back.
        if (attempt <= 1)
        {
            WebView2EnvironmentProvider.TryRepairProfile(profile);
            return;
        }

        // Repair was not enough, so the profile itself is damaged: rebuild it in
        // place. Same folder, no new one - the data directory stays one profile.
        if (attempt == 2 && WebView2EnvironmentProvider.ResetProfile(profile))
            return;

        // The folder cannot even be emptied (something else holds it). This is the
        // only path that adds a directory, and the maintenance sweep removes the
        // abandoned one again.
        try
        {
            WebView2EnvironmentProvider.RotateAfterFailure();
        }
        catch
        {
            // best effort
        }
    }

    /// <summary>
    /// v3.40.0: whether a running WebView2 browser (of ours) has the given profile
    /// folder open. Matching the folder in the command line is the same trick the
    /// idle reaper uses, so both agree on what "ours" means.
    /// </summary>
    public static bool IsProfileHeldByBrowser(string profileFolder)
    {
        if (string.IsNullOrEmpty(profileFolder))
            return false;

        try
        {
            var processes = Process.GetProcessesByName("msedgewebview2");
            try
            {
                foreach (var process in processes)
                {
                    var commandLine = NativeMethods.ProcessCommandLineReader.GetCommandLine(process.Id);
                    if (commandLine?.IndexOf(profileFolder, StringComparison.OrdinalIgnoreCase) >= 0)
                        return true;
                }
            }
            finally
            {
                foreach (var process in processes)
                    process.Dispose();
            }
        }
        catch
        {
            // Cannot tell: assume it is free (the caller only repairs lock markers).
        }

        return false;
    }

    /// <summary>
    /// v3.40.0: shuts every WebView2 control down before the process exits, so
    /// Chromium gets a chance to close cleanly and does not leave the stale lock
    /// markers described in
    /// <see cref="WebView2EnvironmentProvider.TryRepairProfile"/> behind.
    /// </summary>
    public static void ShutdownAll()
    {
        List<WebView2> controls;

        lock (Sync)
        {
            controls = [.. Active];
            Active.Clear();
            _idleGeneration++;
            _idleTimer?.Dispose();
            _idleTimer = null;
        }

        foreach (var webView in controls)
        {
            try
            {
                webView.Dispose();
            }
            catch
            {
                // best effort
            }
        }

        WebView2ControlPool.ClearIdle();
        WebView2EnvironmentCache.Forget();
    }

    public static void Register(WebView2 webView)
    {
        if (webView is null)
            return;

        lock (Sync)
        {
            Active.Add(webView);
            _idleGeneration++;

            // Any activity cancels a pending recycle.
            _idleTimer?.Dispose();
            _idleTimer = null;
        }
    }

    public static void Unregister(WebView2 webView)
    {
        if (webView is null)
            return;

        lock (Sync)
        {
            if (Active.Remove(webView) && Active.Count == 0)
                ArmIdleLocked(webView.Dispatcher);
        }
    }

    private static void ArmIdleLocked(System.Windows.Threading.Dispatcher dispatcher)
    {
        var timeout = SettingHelper.Get("WebView2IdleTimeoutSeconds", 300, "QuickLookNext");
        if (timeout <= 0)
            return;

        var generation = ++_idleGeneration;
        _idleTimer?.Dispose();
        _idleTimer = new Timer(_ =>
        {
            if (!dispatcher.HasShutdownStarted)
                dispatcher.BeginInvoke(new Action(() => OnIdle(generation)));
        }, null, TimeSpan.FromSeconds(Math.Min(timeout, 4294967)), Timeout.InfiniteTimeSpan);
    }

    private static void OnIdle(long generation)
    {
        // A disposed timer may already have queued a callback. Check ownership
        // on the UI thread before touching either the pool or the current timer.
        lock (Sync)
        {
            if (generation != _idleGeneration || Active.Count != 0)
                return;
            _idleTimer?.Dispose();
            _idleTimer = null;
        }

        WebView2ControlPool.ClearIdle();
        WebView2EnvironmentCache.Forget();
        // Closing the last controller lets Chromium shut down gracefully.
        // Other running instances can share this profile.
    }

    private static void ReapBrowserProcesses()
    {
        var dataDir = Path.Combine(SettingHelper.LocalDataPath, @"WebView2_Data");
        if (!Directory.Exists(dataDir))
            return;

        foreach (var process in Process.GetProcessesByName("msedgewebview2"))
        {
            try
            {
                var commandLine = ProcessCommandLineReader.GetCommandLine(process.Id);
                if (commandLine is not null &&
                    commandLine.IndexOf(dataDir, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    ProcessHelper.WriteLog(
                        $"[WebView2Lifecycle] Reaping idle WebView2 process {process.Id} ({dataDir})");
                    process.Kill();
                }
            }
            catch
            {
                // The process may have exited between enumeration and kill.
            }
            finally
            {
                process.Dispose();
            }
        }
    }
}
