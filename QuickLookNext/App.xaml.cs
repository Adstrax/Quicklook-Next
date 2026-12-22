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
using QuickLookNext.Helpers;
using QuickLookNext.NativeMethods;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Violeta.Appearance;

namespace QuickLookNext;

public partial class App : Application
{
    public static readonly string LocalDataPath = SettingHelper.LocalDataPath;
    public static readonly string UserPluginPath = Path.Combine(SettingHelper.LocalDataPath, @"QuickLook.Plugin\");
    // v1.2.16: Assembly.Location points at QuickLook-Next.dll under the .NET apphost,
    // but everything that launches the app (startup shortcut, shell command,
    // restart) must target the executable. Resolve the .exe next to it.
    private static readonly string AssemblyLocation = Assembly.GetExecutingAssembly().Location;

    public static readonly string AppFullPath =
        Path.ChangeExtension(AssemblyLocation, ".exe") is { } exePath && File.Exists(exePath)
            ? exePath
            : AssemblyLocation;

    public static readonly string AppPath = Path.GetDirectoryName(AppFullPath);
    public static readonly bool Is64Bit = Environment.Is64BitProcess;
    public static readonly bool IsArm64 = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
    public static readonly bool IsUWP = ProcessHelper.IsRunningAsUWP();
    public static readonly bool IsWin11 = Environment.OSVersion.Version >= new Version(10, 0, 21996);
    public static readonly bool IsWin10 = !IsWin11 && Environment.OSVersion.Version >= new Version(10, 0);
    public static readonly bool IsPortable = SettingHelper.IsPortableVersion();

    // Hidden test hook (/test-timing): the preview window writes a timing entry
    // whenever content becomes ready (IsBusy -> false) so automated benches
    // can measure the real "spinner until content shows" latency.
    internal static bool IsTimingEnabled { get; private set; }

    // Hidden test hook (/test-startup): record the elapsed time of each
    // startup phase to %TEMP%\ql-smoke\startup.txt so startup bottlenecks can
    // be measured instead of guessed.
    internal static bool IsStartupTimingEnabled { get; private set; }
    private static readonly Stopwatch StartupSw = new();
    private static readonly object StartupDiagLock = new();

    // Smoke-test / bench diagnostics directory. The test scripts redirect it
    // into the repository (E:\Codex\QK-Lite\<version>\ql-smoke) with the
    // QL_SMOKE_DIR environment variable; standalone use keeps the default
    // %TEMP%\ql-smoke.
    internal static string SmokeDir =>
        Environment.GetEnvironmentVariable("QL_SMOKE_DIR")
        ?? Path.Combine(Path.GetTempPath(), "ql-smoke");

    // Hidden test hook (/test-no-focusmonitor): disables the selection-follow
    // polling so automated preview benches are not disturbed by Explorer's
    // current selection.
    internal static bool DisableFocusMonitor { get; private set; }

    // Hidden test hook (/test-preview-diag): the preview window writes
    // preview-backdrop.txt (layered flag + WCA accent result) into SmokeDir
    // after every backdrop application, so tests can assert the acrylic
    // render path really succeeded instead of guessing from pixels.
    internal static bool IsPreviewDiagEnabled { get; private set; }

    // Hidden test hook (/test-memory): record private bytes / working set /
    // managed heap / LOH / GC counts / WebView2 process count into
    // ql-smoke\memory.txt at startup, on every preview open/close and every
    // 10 s while the session runs (see Helpers/MemoryDiagnostics.cs).
    internal static bool IsMemoryDiagnosticsEnabled { get; private set; }

    // v5.0.11: the update prompt's and the download panel's smoke hooks close the
    // window by themselves. They used to decide "am I being tested?" from
    // SmokeDir being set - which it always is (it falls back to %TEMP%\ql-smoke),
    // so the real prompt answered "ignore" two seconds after it appeared. The
    // hooks are now driven by the switches that actually ask for them, and these
    // flags exist so nothing in the shipping path can arm them again.
    internal static bool IsUpdatePromptTestEnabled { get; private set; }

    internal static bool IsUpdateProgressTestEnabled { get; private set; }

    // v5.1.0: same pattern, one more time - the preview warm-up wrote its diagnostics on
    // every start because it asked "is a smoke directory set?" (always yes). The file is
    // written for /test-warmup only now.
    internal static bool IsWarmUpDiagEnabled { get; private set; }

    // The WMI video-controller query used by the blacklist check can take
    // hundreds of milliseconds on some machines. Compute it lazily on a
    // background thread (kicked off in OnStartup) so it never blocks the
    // critical startup path; the first preview may still wait for it once if
    // it hasn't finished by then.
    private static readonly Lazy<bool> _gpuInBlacklist = new(
        () => SystemHelper.IsGPUInBlacklist(),
        LazyThreadSafetyMode.ExecutionAndPublication);

    public static bool IsGPUInBlacklist => _gpuInBlacklist.Value;

    private readonly CancellationTokenSource _lifetimeCts = new();
    private bool _cleanExit = true;
    private Mutex _isRunning;
    // v3.27.0: guards the exception-report window against re-entrancy. If the
    // report itself fails to render, re-showing it from inside the dispatcher
    // exception handler would recurse and flood the log.
    private bool _exceptionReportShowing;
    private bool _exceptionReportFallbackScheduled;
    private Exception _pendingExceptionReport;

    static App()
    {
        var processRenderMode = SettingHelper.Get("ProcessRenderMode", failsafe: (int)RenderMode.Default, "QuickLookNext");
        if (processRenderMode == (int)RenderMode.SoftwareOnly)
        {
            RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;
        }

        // Identify video playback to the Windows media flyout. This must run before
        // the first window is created so the process identity is visible to the shell.
        if (!IsUWP)
        {
            try
            {
                AppUserModel.Register("QuickLook-Next", "QuickLook-Next");
            }
            catch (Exception e)
            {
                ProcessHelper.WriteLog(e.ToString());
            }
        }

        // Explicitly set to PerMonitor to avoid being overridden by the system
        if (SHCore.SetProcessDpiAwareness(SHCore.PROCESS_DPI_AWARENESS.PROCESS_PER_MONITOR_DPI_AWARE) is uint result)
        {
            Debug.WriteLine(
                result == 0 ?
                "DPI Awareness applied successfully" :
                $"DPI Awareness manual setup failed. Error Code: {result}"
            );
        }

    }

    protected override void OnStartup(StartupEventArgs e)
    {
        // Kick off the GPU blacklist check in the background so it overlaps
        // with the rest of startup instead of blocking it.
        RunBackground(() => _ = _gpuInBlacklist.Value, "GPU blacklist probe");

        // v3.28.0: preload the plugin-usage counter on a background thread so
        // the first preview never pays the one-time stats file read.
        RunBackground(PluginUsageTracker.Preload, "Plugin usage preload");

        IsTimingEnabled = e.Args.Contains("/test-timing");
        IsStartupTimingEnabled = e.Args.Contains("/test-startup");
        DisableFocusMonitor = e.Args.Contains("/test-no-focusmonitor");
        IsPreviewDiagEnabled = e.Args.Contains("/test-preview-diag");
        IsMemoryDiagnosticsEnabled = e.Args.Contains("/test-memory");
        IsUpdatePromptTestEnabled = e.Args.Contains("/test-update-prompt");
        IsUpdateProgressTestEnabled = e.Args.Contains("/test-update-progress");
        IsWarmUpDiagEnabled = e.Args.Contains("/test-warmup");
        // The idle-memory release restarts silently. Keep that replacement process cold,
        // otherwise it would warm up again and release itself forever.
        StartupWarmUp.SetColdIdle(e.Args.Contains("/lowmem-idle"));
        if (IsMemoryDiagnosticsEnabled)
            Helpers.MemoryDiagnostics.Start();
        if (IsPreviewDiagEnabled)
        {
            try
            {
                Directory.CreateDirectory(SmokeDir);
                // v5.0.11: the update-prompt hook is what makes a dialog close by
                // itself, so a run has to be able to show whether it is armed.
                File.AppendAllText(Path.Combine(SmokeDir, "topbar-hook.txt"),
                    $"{DateTime.Now:HH:mm:ss.fff} diag-flag-on " +
                    $"update-prompt-hook={IsUpdatePromptTestEnabled} " +
                    $"update-progress-hook={IsUpdateProgressTestEnabled}{Environment.NewLine}");
            }
            catch
            {
                // diagnostics must never affect startup
            }
        }
        if (IsStartupTimingEnabled)
        {
            StartupSw.Start();
            RecordStartupPhase("onstartup-begin");
        }

        if (!EnsureOSVersion()
         || !EnsureFirstInstance(e.Args)
         || !EnsureFolderWritable(SettingHelper.LocalDataPath))
        {
            _cleanExit = false;
            Shutdown();
            return;
        }

        RunListener(e);
        RecordStartupPhase("after-runlistener");

        // Hidden test hook (/test-update-script): writes the real update script for
        // the paths listed in <smokeDir>\update-request.txt and exits, so the smoke
        // test can run the actual file replacement (wait for exit, backup, swap,
        // keep UserData) without downloading a package from GitHub.
        if (e.Args.Contains("/test-update-script"))
        {
            try
            {
                var request = File.ReadAllLines(Path.Combine(SmokeDir, "update-request.txt"));
                File.WriteAllText(
                    Path.Combine(Path.GetTempPath(), "QuickLookNext-update.cmd"),
                    Helpers.Updater.BuildUpdateScriptForTest(
                        request[0], request[1], request[2], request[3]));
            }
            catch (Exception ex)
            {
                ProcessHelper.WriteLog($"/test-update-script failed: {ex}");
            }

            _cleanExit = true;
            Shutdown();
            return;
        }

        // Hidden test hook: open the tray menu once so the smoke test can
        // verify the Mica tray menu renders without errors.
        if (e.Args.Contains("/test-tray-menu"))
        {
            Dispatcher.BeginInvoke(new Action(TrayIconManager.ShowTestMenu),
                System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        // Hidden test hook (/test-plugin-manager): open the plugin management
        // panel once and dump the enumerated plugin list for the smoke test.
        // v5.5.0: /test-monitor-refit writes what the preview sizing and placement would do on
        // every screen this machine has - the mixed-DPI behaviour that a single-monitor machine
        // cannot demonstrate. See Helpers/MonitorDiagnostics.
        if (e.Args.Contains("/test-monitor-refit"))
        {
            try
            {
                Directory.CreateDirectory(SmokeDir);
                File.WriteAllText(Path.Combine(SmokeDir, "monitor-refit.txt"),
                    Helpers.MonitorDiagnostics.Report());
            }
            catch (Exception ex)
            {
                ProcessHelper.WriteLog($"/test-monitor-refit failed: {ex}");
            }
        }

        // Hidden test hook (/test-plugin-catalog): fetch the published plugin
        // catalogue and dump what came back, so the smoke test can check the
        // network path and the entry validation without clicking the panel.
        if (e.Args.Contains("/test-plugin-catalog"))
        {
            Task.Run(() =>
            {
                try
                {
                    Directory.CreateDirectory(SmokeDir);
                    File.WriteAllText(Path.Combine(SmokeDir, "plugin-catalog.txt"),
                        Helpers.PluginCatalog.Diagnose());
                }
                catch (Exception ex)
                {
                    ProcessHelper.WriteLog($"/test-plugin-catalog failed: {ex}");
                }
            });
        }

        if (e.Args.Contains("/test-plugin-manager"))
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var managerWindow = new PluginManagerWindow();
                managerWindow.Show();

                Task.Delay(1500).ContinueWith(_ => Dispatcher.Invoke(() =>
                {
                    try
                    {
                        Directory.CreateDirectory(SmokeDir);
                        File.WriteAllText(
                            Path.Combine(SmokeDir, "plugin-manager.txt"),
                            $"title={managerWindow.Title}\nplugins={managerWindow.DiagnosePlugins()}\n" +
                            $"backdrop={managerWindow.DiagnoseBackdrop()}\nuserPath={App.UserPluginPath}");
                    }
                    catch
                    {
                        // diagnostics must never affect startup
                    }
                }));
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        // Hidden test hook (/test-uninstall-plugin): exercise the user-plugin
        // uninstall happy path against a throwaway folder and record the result.
        if (e.Args.Contains("/test-uninstall-plugin"))
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var testDir = Path.Combine(
                        App.UserPluginPath, "QuickLook.Plugin.TestUninstall." + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(testDir);
                    File.WriteAllText(Path.Combine(testDir, "readme.txt"), "test");

                    var entry = new PluginEntry("TestUninstall", "0.0.0", string.Empty, testDir, true);
                    var ok = PluginManager.GetInstance().UninstallUserPlugin(
                        entry, out var error, out var restartRequired);

                    Directory.CreateDirectory(SmokeDir);
                    File.WriteAllText(Path.Combine(SmokeDir, "plugin-manager-uninstall.txt"),
                        $"ok={ok} restart={restartRequired} exists={Directory.Exists(testDir)} " +
                        $"pendingExists={Directory.Exists(testDir + ".uninstalled")} error={error}");
                }
                catch (Exception ex)
                {
                    try
                    {
                        Directory.CreateDirectory(SmokeDir);
                        File.WriteAllText(Path.Combine(SmokeDir, "plugin-manager-uninstall.txt"),
                            "exception=" + ex);
                    }
                    catch
                    {
                        // diagnostics must never affect startup
                    }
                }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        // Hidden test hook (/test-auto-update): feeds a fake release JSON
        // (ql-smoke\fake-release.json) into the auto-update pipeline so the
        // download / replace / restart flow can be verified end to end.
        // v3.35.0: /test-update-prompt feeds the same fake release into the
        // "update now / ignore" prompt, so the dialog can be exercised (and its
        // answer checked in QuickLookNext.config) without touching GitHub.
        // v5.0.11: /test-update-prompt-hold shows that same prompt but leaves it
        // alone, because the prompt used to answer itself "ignore" two seconds
        // after opening (see App.IsUpdatePromptTestEnabled). That is how the
        // regression is checked: start this, wait, and see the dialog still there.
        if (e.Args.Contains("/test-update-prompt") || e.Args.Contains("/test-update-prompt-hold"))
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var fakePath = Path.Combine(SmokeDir, "fake-release.json");
                    var release = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(fakePath));
                    Updater.PromptForTest(release);
                }
                catch (Exception ex)
                {
                    ProcessHelper.WriteLog($"/test-update-prompt failed: {ex}");
                }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        // v5.0.7: /test-data-cache opens the "data & cache" panel, which measures what the app
        // stores, writes <smokeDir>\data-cache.txt and closes itself again.
        if (e.Args.Contains("/test-data-cache"))
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    DataCacheWindow.ShowWindow(smokeMode: true);
                }
                catch (Exception ex)
                {
                    ProcessHelper.WriteLog($"/test-data-cache failed: {ex}");
                }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        // Local acceptance hook for the update window itself. A test build's
        // version is newer than the latest GitHub release, so a normal update
        // check correctly finds nothing to show. This opens the same real dialog
        // with representative release notes without creating files or updating.
        if (e.Args.Contains("/preview-update-dialog"))
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    UpdateDialog.Ask(UpdateReleaseInfo.Create(
                        "6.8.0",
                        "QuickLook-Next 6.8.0",
                        """
                        ## QuickLook-Next 6.8.0

                        本次更新增强更新说明对不同 GitHub Markdown 写法的兼容性。

                        ### 新增与改进

                        - [x] 支持任务列表和嵌套列表
                        - [x] 支持表格、引用块和相对链接
                        - [ ] 你可以在设置中检查剩余的格式选项
                          - 嵌套列表会保持缩进
                          - 链接会使用系统默认浏览器打开

                        > [!TIP]
                        > GitHub 的提示块会转换成醒目的说明文字。

                        | 格式 | 状态 |
                        | --- | --- |
                        | HTML 与 Markdown 混合 | **已支持** |
                        | 图片替代文本 | **已支持** |

                        <details>
                        <summary>更多兼容性说明</summary>
                        HTML 段落和换行现在也能正常显示。<br>
                        即使发布说明被 HTML 包裹，也不会露出原始标签。
                        </details>

                        ![更新窗口示例](https://example.com/update-dialog.png)

                        [查看完整发布页面][release]

                        [release]: /Adstrax/Quicklook-Next/releases
                        """,
                        "https://github.com/Adstrax/Quicklook-Next/releases",
                        DateTimeOffset.Now.ToString("O")));
                }
                catch (Exception ex)
                {
                    ProcessHelper.WriteLog($"/preview-update-dialog failed: {ex}");
                }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        // Local acceptance hook for the history window. This keeps the real
        // acrylic surface under inspection without requiring a published update.
        if (e.Args.Contains("/preview-update-history"))
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    ChangelogWindow.ShowWindow();
                }
                catch (Exception ex)
                {
                    ProcessHelper.WriteLog($"/preview-update-history failed: {ex}");
                }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        // Hidden test hook (/test-update-now): runs the real "update now" path for
        // the fake release - progress panel, download, install, restart - so the
        // download UI can be verified against an actual package.
        if (e.Args.Contains("/test-update-now"))
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var fakePath = Path.Combine(SmokeDir, "fake-release.json");
                    var release = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(fakePath));
                    // Like the real path (AskAndUpdate): the download runs on a
                    // background thread so the progress panel stays responsive.
                    _ = Task.Run(() => Updater.UpdateNowForTest(release));
                }
                catch (Exception ex)
                {
                    ProcessHelper.WriteLog($"/test-update-now failed: {ex}");
                }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        // Hidden test hook (/test-update-progress): shows the download panel and
        // feeds it a fake download, so the smoke test can check the material and the
        // progress without pulling 62 MB from GitHub.
        if (e.Args.Contains("/test-update-progress"))
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var dialog = UpdateProgressDialog.Show("9.9.9");
                    dialog.Show();
                    dialog.RunSmokeTestHook();
                }
                catch (Exception ex)
                {
                    ProcessHelper.WriteLog($"/test-update-progress failed: {ex}");
                }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        if (e.Args.Contains("/test-auto-update"))
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    var fakePath = Path.Combine(SmokeDir, "fake-release.json");
                    var release = Newtonsoft.Json.Linq.JObject.Parse(File.ReadAllText(fakePath));
                    var ok = Updater.RunAutoUpdate(release);
                    Directory.CreateDirectory(SmokeDir);
                    File.WriteAllText(Path.Combine(SmokeDir, "auto-update.txt"), $"ok={ok}");
                    if (ok)
                        Shutdown();
                }
                catch (Exception ex)
                {
                    try
                    {
                        Directory.CreateDirectory(SmokeDir);
                        File.WriteAllText(Path.Combine(SmokeDir, "auto-update.txt"), "exception=" + ex);
                    }
                    catch
                    {
                        // diagnostics must never affect startup
                    }
                }
            }), System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        }

        // First instance: run and preview this file
        if (e.Args.Any())
        {
            try
            {
                var path = Path.GetFullPath(e.Args.First());
                if (Directory.Exists(path) || File.Exists(path))
                    PostPreviewRequest(path);
            }
            catch
            {
                // Invalid path, ignore
            }
        }

        // Exception handling events which are not caught in the Task thread
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            ProcessHelper.WriteLog(e.Exception.ToString());
            e.SetObserved();
        };

        // Exception handling events which are not caught in UI thread
        DispatcherUnhandledException += (_, e) =>
        {
            // https://learn.microsoft.com/en-us/troubleshoot/developer/dotnet/framework/general/wpf-render-thread-failures
            if (e.Exception.Message.StartsWith("UCEERR_RENDERTHREADFAILURE")
             && e.Exception.Message.Contains("0x88980406"))
            {
                ProcessHelper.WriteLog(e.Exception.ToString());

                // Under this exception, WPF rendering has crashed
                // and the user must be notified using native MessageBox
                var result = User32.MessageBoxW(
                    new WindowInteropHelper(Current.MainWindow).Handle,
                    $"""
                    {e.Exception.Message} was most often due to a lack of graphics resources or hardware/driver constraints when attempting to allocate large textures.

                    Although not usually recommended, would you prefer to use software rendering exclusively?
                    """,
                    "Fatal",
                    User32.MessageBoxType.YesNo | User32.MessageBoxType.IconError | User32.MessageBoxType.DefButton2
                );

                if (result == User32.MessageBoxResult.IDYES)
                {
                    SettingHelper.Set("ProcessRenderMode", (int)RenderMode.SoftwareOnly, "QuickLookNext");
                }

                TrayIconManager.GetInstance().Restart(forced: true);
                e.Handled = true;
                return;
            }

            if (_exceptionReportShowing &&
                ExceptionReportDiagnostics.IsReportSurfaceFailure(e.Exception))
            {
                ScheduleNativeExceptionFallback(e.Exception);
                e.Handled = true;
                return;
            }

            try
            {
                ProcessHelper.WriteLog(e.Exception.ToString());

                if (_exceptionReportShowing)
                {
                    e.Handled = true;
                    return;
                }

                PresentExceptionReport(e.Exception);
            }
            catch (Exception ex)
            {
                ProcessHelper.WriteLog(ex.ToString());
                ScheduleNativeExceptionFallback(e.Exception);
            }
            finally
            {
                e.Handled = true;
            }
        };

        // Exception handling events which are not caught in Non-UI thread
        // Such as a child thread created by ourself
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            try
            {
                if (e.ExceptionObject is Exception ex)
                {
                    ProcessHelper.WriteLog(ex.ToString());
                    Current?.Dispatcher?.BeginInvoke(
                        () => PresentExceptionReport(ex),
                        System.Windows.Threading.DispatcherPriority.Send);
                }
            }
            catch (Exception ex)
            {
                ProcessHelper.WriteLog(ex.ToString());
            }
            finally
            {
                // Ignore
            }
        };

        // We should improve the performance of the CLI application
        // Therefore, the time-consuming initialization code can't be placed before `OnStartup`
        base.OnStartup(e);
        RecordStartupPhase("after-base-onstartup");

        // Set initial theme based on system settings
        ThemeManager.Apply(OSThemeHelper.AppsUseDarkTheme() ? ApplicationTheme.Dark : ApplicationTheme.Light);
        RecordStartupPhase("after-theme");

        // Cold idle has no plugin dialogs. Leave Harmony unloaded until a real session.
        if (!StartupWarmUp.IsColdIdle)
            ScheduleMessageBoxPatch();

        CheckUpdate();

        // v3.40.0: a failed update used to be silent (the app just came back at the
        // old version); tell the user what happened and where to get the package.
        RunAfterDelay(
            TimeSpan.FromSeconds(4),
            () => Dispatcher.Invoke(Updater.ReportLastUpdateResult),
            "Update result reporting");

        CheckAndRegisterPluginIcon();
        RecordStartupPhase("onstartup-end");

        // v3.42.0: the first preview of each family is the expensive one (panel
        // XAML/JIT, native libraries, WebView2 environment). Prepare the families
        // this user actually opens, in the background, while they are still busy
        // elsewhere - see PreviewWarmUp for the measurements behind it.
        Helpers.PreviewWarmUp.Start();
    }

    internal void ScheduleMessageBoxPatch()
    {
        // v1.2.33: MessageBox patching (Harmony/MonoMod) costs ~1.2 s of UI
        // thread time on .NET 10, blocking the tray from becoming responsive.
        // Defer it to a background task: until the patch lands, MessageBox
        // calls simply use the default WPF dialog (same behavior, different
        // look), and the patch is process-wide once applied.
        RunAfterDelay(TimeSpan.FromSeconds(3), () =>
        {
            MessageBoxPatcher.Initialize();
            RecordStartupPhase("messagebox-patch-done");
        }, "MessageBox patch", waitForPreviewQuiet: true);
        RecordStartupPhase("after-messagebox-patch-deferred");
    }

    private void PresentExceptionReport(Exception exception)
    {
        if (exception is null || _exceptionReportShowing)
            return;

        _exceptionReportShowing = true;
        _pendingExceptionReport = exception;

        try
        {
            Wpf.Ui.Violeta.Controls.ExceptionReport.Show(exception);
        }
        catch (Exception reportError)
        {
            ProcessHelper.WriteLog($"Built-in exception report failed: {reportError}");
            ScheduleNativeExceptionFallback(exception);
        }
        finally
        {
            if (!_exceptionReportFallbackScheduled)
                ResetExceptionReportState();
        }
    }

    private void ScheduleNativeExceptionFallback(Exception surfaceFailure)
    {
        if (_exceptionReportFallbackScheduled)
            return;

        _exceptionReportFallbackScheduled = true;
        ProcessHelper.WriteLog($"Built-in exception report surface failed: {surfaceFailure}");

        var original = _pendingExceptionReport ?? surfaceFailure;
        Current?.Dispatcher?.BeginInvoke(() =>
        {
            try
            {
                foreach (var window in Current.Windows.OfType<Window>().ToArray())
                {
                    if (window.GetType().FullName != "Wpf.Ui.Violeta.Controls.ExceptionWindow")
                        continue;

                    try
                    {
                        window.Close();
                    }
                    catch (Exception ex)
                    {
                        ProcessHelper.WriteLog($"Closing the failed exception window did not succeed: {ex}");
                    }
                }

                ShowNativeExceptionFallback(original);
            }
            finally
            {
                ResetExceptionReportState();
            }
        }, System.Windows.Threading.DispatcherPriority.Send);
    }

    private static void ShowNativeExceptionFallback(Exception exception)
    {
        try
        {
            var owner = Current?.MainWindow;
            var handle = owner is null ? 0 : new WindowInteropHelper(owner).Handle;
            User32.MessageBoxW(
                handle,
                ExceptionReportDiagnostics.BuildFallbackMessage(exception),
                "QuickLook-Next",
                User32.MessageBoxType.Ok |
                User32.MessageBoxType.IconError |
                User32.MessageBoxType.SetForeground);
        }
        catch (Exception ex)
        {
            ProcessHelper.WriteLog($"Native exception fallback failed: {ex}");
        }
    }

    private void ResetExceptionReportState()
    {
        _pendingExceptionReport = null;
        _exceptionReportFallbackScheduled = false;
        _exceptionReportShowing = false;
    }

    internal static void RecordStartupPhase(string phase)
    {
        if (!IsStartupTimingEnabled)
            return;

        try
        {
            var dir = SmokeDir;
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "startup.txt"),
                $"{StartupSw.ElapsedMilliseconds}|{phase}{Environment.NewLine}");
        }
        catch
        {
            // The hook is for measurement only; never break startup.
        }
    }

    /// <summary>
    /// /test-startup diagnostic: record how long each plugin's Init took so
    /// startup bottlenecks can be attributed to a specific plugin instead of
    /// measured as one opaque "plugins-inited" number.
    /// </summary>
    internal static void RecordPluginInitPhase(string pluginName, long elapsedMs)
    {
        if (!IsStartupTimingEnabled)
            return;

        try
        {
            // Plugin Inits run on parallel worker threads; serialize the
            // append so lines never interleave.
            lock (StartupDiagLock)
            {
                var dir = SmokeDir;
                Directory.CreateDirectory(dir);
                File.AppendAllText(
                    Path.Combine(dir, "plugin-init.txt"),
                    $"{elapsedMs}|{pluginName}{Environment.NewLine}");
            }
        }
        catch
        {
            // The hook is for measurement only; never break startup.
        }
    }

    /// <summary>
    /// /test-startup diagnostic: separates an eager or lazy plugin's assembly load,
    /// type inspection and instance creation. A plugin that looks slow in the total
    /// startup phase can then be attributed to one of those three costs.
    /// </summary>
    internal static void RecordPluginLoadPhase(string pluginName, string stage, long elapsedMs)
    {
        if (!IsStartupTimingEnabled)
            return;

        try
        {
            // Plugins load in parallel; one line per stage keeps the file parseable.
            lock (StartupDiagLock)
            {
                var dir = SmokeDir;
                Directory.CreateDirectory(dir);
                File.AppendAllText(
                    Path.Combine(dir, "plugin-load.txt"),
                    $"{elapsedMs}|{pluginName}|{stage}{Environment.NewLine}");
            }
        }
        catch
        {
            // The hook is for measurement only; never break startup.
        }
    }

    /// <summary>
    /// /test-timing diagnostic: one line per preview stage, with the UTC timestamp
    /// and the file being previewed, so a slow "request -> ready" number can be
    /// attributed to plugin matching, Prepare, View or the first layout.
    /// </summary>
    internal static void RecordPreviewPhase(string stage, string path)
    {
        if (!IsTimingEnabled)
            return;

        try
        {
            var dir = SmokeDir;
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "preview-phases.txt"),
                $"{DateTime.UtcNow:o}|{stage}|{path}{Environment.NewLine}");
        }
        catch
        {
            // The hook is for measurement only; never break a preview.
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _lifetimeCts.Cancel();
        base.OnExit(e);

        if (!_cleanExit)
            return;

        PluginUsageTracker.Flush();

        var mutex = Interlocked.Exchange(ref _isRunning, null);
        if (mutex != null)
        {
            try
            {
                mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // The mutex was not owned by this thread; nothing to release.
            }
            finally
            {
                mutex.Dispose();
            }
        }

        PipeServerManager.GetInstance().Dispose();
        TrayIconManager.GetInstance().Dispose();
        KeystrokeDispatcher.GetInstance().Dispose();
        Helpers.PreviewMouseHook.GetInstance().Dispose();
        ViewWindowManager.GetInstance().Dispose();
    }

    private bool EnsureOSVersion()
    {
        if (!ProcessHelper.IsOnWindows10S())
            return true;

        MessageBox.Show("This application does not run on Windows 10 S.");

        return false;
    }

    private bool EnsureFolderWritable(string folder)
    {
        try
        {
            var path = FileHelper.CreateTempFile(folder);
            File.Delete(path);
        }
        catch
        {
            MessageBox.Show(string.Format(TranslationHelper.Get("APP_PATH_NOT_WRITABLE"), folder), "QuickLook-Next",
                MessageBoxButton.OK, MessageBoxImage.Error);

            return false;
        }

        return true;
    }

    private bool EnsureFirstInstance(string[] args)
    {
        _isRunning = new Mutex(true, StartupForwarder.MutexName, out bool isFirst);

        if (isFirst)
            return true;

        // Second instance: preview this file
        if (args.Any())
        {
            try
            {
                var path = Path.GetFullPath(args.First());
                if (Directory.Exists(path) || File.Exists(path))
                {
                    if (PostPreviewRequest(path, [.. args.Skip(1)]))
                        return false;

                    // Delivery failed even after the retries: the running instance is stuck, so
                    // fall through to the "already running" message instead of vanishing.
                }
            }
            catch
            {
                // Invalid path, continue to show duplicate message
            }
        }

        // Second instance: duplicate
        MessageBox.Show(TranslationHelper.Get("APP_SECOND_TEXT"), TranslationHelper.Get("APP_SECOND"),
            MessageBoxButton.OK, MessageBoxImage.Information);

        return false;
    }

    private const int PreviewRequestAttempts = 4;
    private const int PreviewRequestTimeoutMs = 600;
    private const int PreviewRequestRetryDelayMs = 250;

    /// <summary>
    /// v5.1.0: hands a preview request to the pipe server, retrying while the listener comes up.
    /// One attempt used to be all there was, and when it landed in the gap between two accepted
    /// connections the request disappeared without a trace: the shell looked like it did nothing,
    /// and a second instance fell through to the "already running" dialog for a perfectly valid
    /// path. The server accepts one connection at a time, so that gap is real, not theoretical.
    /// </summary>
    private static bool PostPreviewRequest(string path, string[] options = null)
    {
        for (var attempt = 1; attempt <= PreviewRequestAttempts; attempt++)
        {
            if (PipeServerManager.PostMessage(PipeMessages.Toggle, path, options, PreviewRequestTimeoutMs))
                return true;

            if (attempt < PreviewRequestAttempts)
                Thread.Sleep(PreviewRequestRetryDelayMs);
        }

        ProcessHelper.WriteLog(
            $"The preview request for \"{path}\" was not delivered after {PreviewRequestAttempts} attempts.");

        return false;
    }

    private void CheckUpdate()
    {
        if (SettingHelper.Get("DisableAutoUpdateCheck", false))
            return;

        // v3.35.0: check once a day instead of once a month. The 30 day window is
        // why a freshly updated install (which stamps the check on every successful
        // start) never noticed the next release for weeks.
        if (DateTime.Now.Ticks - SettingHelper.Get<long>("LastUpdateTicks") < TimeSpan.FromDays(1).Ticks)
            return;

        // v3.31.0: the "last checked" stamp is written by Updater itself, once
        // the release API call actually succeeded (see Updater.CheckForUpdates).
        // Writing it here marked the check as done even when it failed offline.
        RunAfterDelay(
            TimeSpan.FromMinutes(2),
            () => Updater.CheckForUpdates(true),
            "Automatic update check");
    }

    private void CheckAndRegisterPluginIcon()
    {
        // TODO: only /register-plugin-icon command to register plugin icon immediately, and can be removed
        RunAfterDelay(
            TimeSpan.FromSeconds(3),
            PluginIconRegistrationHelper.CheckAndRegisterPluginIcon,
            "Plugin icon registration");
    }

    /// <summary>
    /// Runs best-effort startup work after a delay and skips it when the application is
    /// already exiting. Exceptions are logged instead of escaping an unobserved task.
    /// </summary>
    private void RunAfterDelay(TimeSpan delay, Action action, string operation, bool waitForPreviewQuiet = false)
    {
        _ = Task.Run(async () =>
        {
            var token = _lifetimeCts.Token;
            try
            {
                await Task.Delay(delay, token).ConfigureAwait(false);
                if (waitForPreviewQuiet)
                {
                    int remaining;
                    while ((remaining = PreviewWarmUp.RemainingQuietDelayMs) > 0)
                        await Task.Delay(remaining, token).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                action();
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Application shutdown won the race; there is no work left to do.
            }
            catch (Exception ex)
            {
                ProcessHelper.WriteLog($"{operation} failed: {ex}");
            }
        });
    }

    /// <summary>
    /// Runs best-effort startup work off the UI thread. The app lifetime token only
    /// prevents work that has not started yet; operations that accept a token should
    /// use the overload so they can stop as soon as the app exits.
    /// </summary>
    private void RunBackground(Action action, string operation)
        => RunBackground(_ => action(), operation);

    private void RunBackground(Action<CancellationToken> action, string operation)
    {
        _ = Task.Run(() =>
        {
            var token = _lifetimeCts.Token;
            if (token.IsCancellationRequested)
                return;

            try
            {
                action(token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                // Shutdown won the race.
            }
            catch (Exception ex)
            {
                ProcessHelper.WriteLog($"{operation} failed: {ex}");
            }
        });
    }

    private void RunListener(StartupEventArgs e)
    {
        RecordStartupPhase("runlistener-begin");

        // Overlap background plugin discovery with tray setup. Native services must be ready first.
        NativeMethods.QuickLookNext.Init();
        RecordStartupPhase("after-native-init");

        if (StartupWarmUp.IsEnabled)
        {
            PluginManager.GetInstance();
            RecordStartupPhase("after-plugin-manager");
        }

        TrayIconManager.Start();
        RecordStartupPhase("after-tray-start");

        if (!e.Args.Contains("/autorun") && !IsUWP)
            TrayIconManager.ShowNotification(string.Empty, TranslationHelper.Get("APP_START"));
        RecordStartupPhase("after-tray-notification");

        if (e.Args.Contains("/first"))
            AutoStartupHelper.CreateAutorunShortcut();

        ViewWindowManager.GetInstance();
        RecordStartupPhase("after-view-window-manager");

        KeystrokeDispatcher.GetInstance();
        RecordStartupPhase("after-keyboard-hook");

        // v5.6.9: the mouse hook belongs to the process, not to the preview window - the middle button
        // has to work before anything has been previewed, and the window only exists after that (see
        // PreviewMouseHook).
        Helpers.PreviewMouseHook.GetInstance();
        RecordStartupPhase("after-mouse-hook");

        PipeServerManager.GetInstance();
        RecordStartupPhase("after-pipe-server");

        // v5.6.1: keep the plugin catalogue fresh without waiting for someone to
        // open the panel and press refresh - one ~30 KB request in the
        // background, and a failure simply leaves the cached list in place.
        // Skipped in the hidden test modes, which have to stay hermetic, and when
        // the user turned automatic checks off, so nobody who asked for no
        // background network traffic gets any.
        var hiddenTestMode = e.Args.Any(a => a.StartsWith("/test-", StringComparison.OrdinalIgnoreCase));
        if (!hiddenTestMode && !SettingHelper.Get("DisableAutoUpdateCheck", false))
        {
            RunBackground(
                token => Helpers.PluginCatalog.Load(out _, forceRefresh: true, cancellationToken: token),
                "Plugin catalogue refresh");
        }
    }
}
