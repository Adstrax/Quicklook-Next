// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

// QuickLookNext Lite: managed implementation of the shell integration that the full
// QuickLookNext performed through the native QuickLookNext.Native32/64/arm64 DLLs.
// Covers Explorer and Desktop (the space-key path). No C++/ATL toolchain required.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;

namespace QuickLookNext.NativeMethods;

internal static class QuickLookNext
{
    private const int S_OK = 0;
    private const int MaxPath = 32767;
    private const int SWC_DESKTOP = 8;
    private const int SWFO_NEEDDISPATCH = 1;
    private const int SVGIO_SELECTION = 0x1;
    private const uint SVGIO_ALLVIEW = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    // Selection flags for IFolderView::SelectItem.
    private const uint SVSI_SELECT = 0x1;
    private const uint SVSI_DESELECTOTHERS = 0x4;
    private const uint SVSI_ENSUREVISIBLE = 0x8;
    private const uint SVSI_FOCUSED = 0x10;

    // SHGetNameFromIDList: the display name of an item, without going through the data object.
    private const int SIGDN_NORMALDISPLAY = 0x0;

    /// <summary>
    /// v5.6.7: "parent relative parsing" - the item's own name, extension included. The display name
    /// above is what Explorer shows, and Explorer hides known extensions by default, so "photo.jpg"
    /// comes back as "photo" and never matches the file being previewed.
    /// </summary>
    private const int SIGDN_PARENTRELATIVEPARSING = unchecked((int)0x80018001);

    /// <summary>
    /// v5.6.9: the item's full path. The mouse's middle button previews the item it is pointing at,
    /// and the preview needs the path, not the name.
    /// </summary>
    private const int SIGDN_FILESYSPATH = unchecked((int)0x80058000);

    // Both Shell name APIs return CoTaskMem strings. LPWStr out parameters let the
    // interop marshaler copy and free them, including on early returns.
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetNameFromIDList(IntPtr pidl, int sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);

    [DllImport("shell32.dll")]
    private static extern void ILFree(IntPtr pidl);

    /// <summary>v5.6.10: the desktop folder, for resolving the name of a desktop icon to a path.</summary>
    [DllImport("shell32.dll")]
    private static extern int SHGetDesktopFolder(out IntPtr ppshf);

    /// <summary>v5.6.9: builds the item of a folder-relative PIDL, so its real path can be asked for.</summary>
    [DllImport("shell32.dll")]
    private static extern int SHCreateItemWithParent(IntPtr pidlParent, IntPtr psfParent, IntPtr pidl,
        ref Guid riid, out IntPtr ppvItem);

    /// <summary>
    /// v5.6.6: asks Explorer to move its selection by <paramref name="delta"/> items - what the
    /// preview does when the mouse's back/forward buttons are pressed over it.
    ///
    /// <para>
    /// Moving Explorer's selection rather than switching the preview directly keeps the two in
    /// step: the highlight in the folder window follows, and the preview follows the selection
    /// through the same path the arrow keys already use. The Shell does not wrap around, so
    /// stepping past either end does nothing.
    /// </para>
    /// </summary>
    /// <summary>
    /// v5.6.7: asks Explorer to move its selection by <paramref name="delta"/> items - what the
    /// preview does when the mouse's back/forward buttons are pressed over it.
    ///
    /// <para>
    /// Moving Explorer's selection rather than switching the preview directly keeps the two in step:
    /// the highlight in the folder window follows, and the preview follows the selection through the
    /// same path the arrow keys already use.
    /// </para>
    ///
    /// <para>
    /// <paramref name="currentFile"/> is how the right folder window is found. The first pass only
    /// accepts a window whose *focused* item is that file - which is the window the preview came from
    /// - and only if none matches does the second pass look through every window's items by name. The
    /// foreground window is not relied on: it is the folder window only while the user is in it, and
    /// the preview is under the cursor when these buttons are pressed.
    /// </para>
    /// </summary>
    internal static bool TryMoveSelection(int delta, string currentFile, out string report)
        => TryMoveSelection(delta, currentFile, out report, out _);

    internal static bool TryMoveSelection(int delta, string currentFile, out string report,
        out string selectedPath)
    {
        var request = new MoveSelectionRequest
        {
            Delta = delta,
            CurrentFile = currentFile,
        };

        if (!request.Submit(1500))
        {
            selectedPath = string.Empty;
            report = "shell navigation unavailable";
            return false;
        }

        report = request.Report ?? string.Empty;
        selectedPath = request.SelectedPath ?? string.Empty;
        return request.Moved;
    }

    private static bool TryMoveSelectionCore(MoveSelectionRequest request, int delta, string currentFile, out string report,
        out string selectedPath)
    {
        report = string.Empty;
        selectedPath = string.Empty;

        if (string.IsNullOrEmpty(currentFile))
        {
            report = "no file to step from";
            return false;
        }

        var name = Path.GetFileName(currentFile);
        var browsers = FindShellBrowsers(out var searched);
        try
        {
            foreach (var browser in browsers)
            {
                // Fast path: the window whose focused item is the file being previewed.
                if (TryMoveInView(request, browser, delta, name, mustMatchFocus: true, out selectedPath))
                {
                    report = MoveReport(delta);
                    return true;
                }
            }

            foreach (var browser in browsers)
            {
                if (TryMoveInView(request, browser, delta, name, mustMatchFocus: false, out selectedPath))
                {
                    report = $"{MoveReport(delta)} (by name)";
                    return true;
                }
            }

            report = $"nothing to step to (windows={browsers.Count}, considered={searched}, file={name})";
            return false;
        }
        catch (Exception e)
        {
            report = $"step failed: {e.Message}";
            Debug.WriteLine(e);
            return false;
        }
        finally
        {
            foreach (var browser in browsers)
                Marshal.ReleaseComObject(browser);
        }
    }

    internal static bool SameSelectionPath(string expected, string candidate) =>
        !string.IsNullOrEmpty(expected) &&
        string.Equals(expected, candidate, StringComparison.OrdinalIgnoreCase);

    private static string MoveReport(int delta) => delta switch
    {
        0 => "selected the file",
        > 0 => "stepped to the next file",
        _ => "stepped to the previous file",
    };

    /// <summary>
    /// v5.6.9: select a file in its folder window, so the highlight follows a preview the mouse opened.
    /// The same walk as <see cref="TryMoveSelection"/>, with the step set to zero.
    /// </summary>
    internal static bool TrySelectFile(string path, out string report) => TryMoveSelection(0, path, out report);

    /// <summary>
    /// Moves the selection inside one folder view. <paramref name="mustMatchFocus"/> restricts it to
    /// views whose focused item is <paramref name="name"/>, which is what makes the first pass pick
    /// the right window instead of a random one showing a file with the same name.
    /// </summary>
    private static bool TryMoveInView(MoveSelectionRequest request, IShellBrowser browser, int delta, string name, bool mustMatchFocus,
        out string selectedPath)
    {
        selectedPath = string.Empty;
        IShellView view = null;

        try
        {
            if (request.Expired || browser.QueryActiveShellView(out view) != S_OK || view == null)
                return false;

            if (view is not IFolderView folderView)
                return false;

            if (folderView.ItemCount(SVGIO_ALLVIEW, out var count) != S_OK || count <= 0)
                return false;

            bool MatchesAnchor(IFolderView folder, int item) =>
                SameSelectionPath(request.CurrentFile, ItemFileSystemPath(folder, item));

            var index = -1;
            if (folderView.GetFocusedItem(out var focused) == S_OK && focused >= 0 && focused < count &&
                MatchesAnchor(folderView, focused))
            {
                index = focused;
            }
            else if (mustMatchFocus)
            {
                return false;
            }
            else
            {
                // Display names can hide extensions. Resolve candidates against
                // the full path in one pass, including across multiple windows.
                for (var i = 0; i < count && !request.Expired; i++)
                {
                    if (NameMatches(ItemName(folderView, i), name) && MatchesAnchor(folderView, i))
                    {
                        index = i;
                        break;
                    }
                }
            }

            if (index < 0)
                return false;

            var target = index + delta;
            if (request.Expired || target < 0 || target >= count)
                return false;

            if (folderView.SelectItem(target,
                    SVSI_SELECT | SVSI_DESELECTOTHERS | SVSI_FOCUSED | SVSI_ENSUREVISIBLE) != S_OK)
                return false;

            selectedPath = ItemFileSystemPath(folderView, target);
            return true;
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            return false;
        }
        finally
        {
            if (view != null)
                Marshal.ReleaseComObject(view);
        }
    }

    /// <summary>
    /// The item's name, with its extension when the shell can give one (the display name drops it
    /// when Explorer is set to hide known extensions, which is the default).
    /// </summary>
    private static string ItemName(IFolderView folderView, int index)
    {
        if (folderView.Item(index, out var pidl) != S_OK || pidl == IntPtr.Zero)
            return string.Empty;

        try
        {
            foreach (var kind in new[] { SIGDN_PARENTRELATIVEPARSING, SIGDN_NORMALDISPLAY })
            {
                if (SHGetNameFromIDList(pidl, kind, out var value) == S_OK)
                {
                    if (!string.IsNullOrEmpty(value))
                        return value;
                }
            }

            return string.Empty;
        }
        finally
        {
            ILFree(pidl);
        }
    }

    /// <summary>
    /// Whether an item is the file being previewed. The second test covers the display name the shell
    /// gives when Explorer hides extensions ("photo" for "photo.jpg").
    /// </summary>
    private static bool NameMatches(string itemName, string fileName)
    {
        if (string.IsNullOrEmpty(itemName))
            return false;

        if (string.Equals(itemName, fileName, StringComparison.OrdinalIgnoreCase))
            return true;

        return string.Equals(
            Path.GetFileNameWithoutExtension(itemName),
            Path.GetFileNameWithoutExtension(fileName),
            StringComparison.OrdinalIgnoreCase);
    }

    private static IShellBrowser GetWindowBrowser(object dispatch)
    {
        if (dispatch == null)
            return null;

        try
        {
            var provider = (IServiceProvider)dispatch;
            var browserIid = IID_IShellBrowser;
            return provider.QueryService(ref browserIid, ref browserIid, out var browser) == S_OK
                ? browser
                : null;
        }
        finally
        {
            Marshal.ReleaseComObject(dispatch);
        }
    }

    /// <summary>
    /// Every folder window's shell browser, foreground first. The order matters: the first pass
    /// wants the window the user is working in.
    /// </summary>
    private static List<IShellBrowser> FindShellBrowsers(out int searched)
    {
        var browsers = new List<IShellBrowser>();
        searched = 0;

        var shellWindowsType = Type.GetTypeFromCLSID(CLSID_ShellWindows);
        if (shellWindowsType == null)
            return browsers;

        object shellWindows = Activator.CreateInstance(shellWindowsType);
        try
        {
            dynamic windows = shellWindows;
            var count = (int)windows.Count;
            var foreground = GetForegroundWindow();
            var tabWindow = FindWindowEx(foreground, IntPtr.Zero, "ShellTabWindowClass", null);

            for (var i = 0; i < count; i++)
            {
                try
                {
                    var browser = GetWindowBrowser((object)windows.Item(i));
                    if (browser == null)
                        continue;

                    browsers.Add(browser);
                    searched++;

                    if (browser.GetWindow(out var phwnd) == S_OK &&
                        (phwnd == foreground || (tabWindow != IntPtr.Zero && tabWindow == phwnd)))
                    {
                        browsers.RemoveAt(browsers.Count - 1);
                        browsers.Insert(0, browser);
                    }
                }
                catch (Exception e)
                {
                    Debug.WriteLine(e);
                }
            }

            return browsers;
        }
        finally
        {
            Marshal.ReleaseComObject(shellWindows);
        }
    }
    private const short CF_HDROP = 15;
    private const int TYMED_HGLOBAL = 1;
    private const int DVASPECT_CONTENT = 1;

    private static readonly Guid IID_IDataObject = new("0000010E-0000-0000-C000-000000000046");
    private static readonly Guid IID_IShellBrowser = new("000214E2-0000-0000-C000-000000000046");
    private static readonly Guid IID_IServiceProvider = new("6D5140C1-7436-11CE-8034-00AA006009FA");
    private static readonly Guid IID_IShellFolder = new("000214E6-0000-0000-C000-000000000046");
    private static readonly Guid IID_IShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");
    private static readonly Guid CLSID_ShellWindows = new("9BA05972-F6A8-11CF-A442-00A0C90A8F39");

    internal enum FocusedWindowType
    {
        Invalid,
        Desktop,
        Explorer,
        Dialog,
        Everything,
        DOpus,
        MultiCommander,
        IDM,
        FilePilot,
        DeskBox,
    }

    internal static void Init()
    {
        // Lite build: shell integration is fully managed; nothing to initialize.
    }

    internal static FocusedWindowType GetFocusedWindowType()
    {
        var hwnd = GetForegroundWindow();
        if (hwnd == IntPtr.Zero)
            return FocusedWindowType.Invalid;

        // Read the foreground thread once. Attaching input queues can change
        // keyboard state and couple our hook to an unresponsive Explorer.
        var threadId = GetWindowThreadProcessId(hwnd, out _);
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        if (threadId == 0 || !GetGUIThreadInfo(threadId, ref info) ||
            info.flags != 0 || info.hwndCaret != IntPtr.Zero)
            return FocusedWindowType.Invalid;

        var cls = GetClassNameString(hwnd);

        // Desktop
        if (cls is "WorkerW" or "Progman")
        {
            if (FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                return FocusedWindowType.Desktop;
        }

        // File Explorer
        if (cls is "ExploreWClass" or "CabinetWClass")
        {
            if (!IsExplorerSearchBoxFocused(info.hwndFocus))
                return FocusedWindowType.Explorer;
        }

        // Open/save dialogs
        if (cls == "#32770")
        {
            if (FindWindowEx(hwnd, IntPtr.Zero, "DUIViewWndClassName", null) != IntPtr.Zero
                && !IsExplorerSearchBoxFocused(info.hwndFocus))
                return FocusedWindowType.Dialog;
        }

        return FocusedWindowType.Invalid;
    }

    // Shell COM (SHDocVw/ShellWindows) must run on an STA thread. Reuse a single
    // dedicated worker instead of creating and joining a new thread on every
    // call. No WPF Dispatcher here:
    // a plain STA worker + blocking queue matches the previously working
    // thread-per-call behaviour most closely.
    private static readonly BlockingCollection<ShellRequest> ShellQueue = new(8);
    private static readonly Thread SelectionWorker = CreateSelectionWorker();

    // v5.6.9: the same worker also answers "which item is under this screen point" for the mouse's
    // middle button, so the queue carries both kinds of request.
    internal abstract class ShellRequest
    {
        private readonly ManualResetEventSlim _done = new(false);
        private volatile bool _expired;

        public bool Expired => _expired;

        public bool Submit(int timeoutMs) => SubmitTo(ShellQueue, timeoutMs);

        internal bool SubmitTo(BlockingCollection<ShellRequest> queue, int timeoutMs)
        {
            if (!queue.TryAdd(this))
                return false;
            if (_done.Wait(timeoutMs))
                return true;

            // A running COM call cannot be aborted. Skip queued requests and
            // stop a late folder scan before it changes Explorer's selection.
            _expired = true;
            return false;
        }

        public abstract void Run();

        public void Complete()
        {
            try
            {
                if (!Expired)
                    Run();
            }
            catch (Exception e)
            {
                Debug.WriteLine(e);
            }
            finally
            {
                _done.Set();
            }
        }
    }

    private sealed class SelectionRequest : ShellRequest
    {
        public string Result;

        public override void Run()
        {
            var path = ReadSelectionCore() ?? string.Empty;
            if (path.Length > 2 && path[0] == '"' && path[^1] == '"')
                path = path[1..^1];
            if (!Expired)
                Result = ResolveShortcut(path);
        }
    }

    private sealed class ItemAtPointRequest : ShellRequest
    {
        public int X;
        public int Y;
        public IntPtr UnderCursor;
        public string Path;
        public string Report;

        public override void Run()
        {
            Path = ReadItemAtPointCore(X, Y, UnderCursor, out var report);
            Report = report;
        }
    }

    private sealed class MoveSelectionRequest : ShellRequest
    {
        public int Delta;
        public string CurrentFile;
        public string Report;
        public string SelectedPath;
        public bool Moved;

        public override void Run() =>
            Moved = TryMoveSelectionCore(this, Delta, CurrentFile, out Report, out SelectedPath);
    }

    private static Thread CreateSelectionWorker()
    {
        var thread = new Thread(SelectionWorkerLoop)
        {
            IsBackground = true,
            Name = "QuickLookNext.ShellSelection",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return thread;
    }

    private static void SelectionWorkerLoop()
    {
        foreach (var request in ShellQueue.GetConsumingEnumerable())
            request.Complete();
    }

    internal static string GetCurrentSelection()
    {
        var request = new SelectionRequest();
        if (!request.Submit(500))
            return string.Empty;

        return request.Result ?? string.Empty;
    }

    /// <summary>
    /// v5.6.9: the full path of the folder item under a screen point - what the mouse's middle button
    /// previews. The point is resolved through the folder view of the window under the cursor, so two
    /// folder windows showing the same names cannot be confused. <paramref name="underCursor"/> is the
    /// window the hook already found under the cursor.
    /// </summary>
    internal static bool TryGetItemPathAt(int x, int y, IntPtr underCursor, out string path, out string report, out bool unavailable)
    {
        var request = new ItemAtPointRequest { X = x, Y = y, UnderCursor = underCursor };
        unavailable = !request.Submit(1000);
        if (unavailable)
        {
            path = string.Empty;
            report = "shell hit test unavailable";
            return false;
        }

        path = request.Path ?? string.Empty;
        report = request.Report ?? string.Empty;
        return !string.IsNullOrEmpty(path);
    }

    private static string ReadItemAtPointCore(int x, int y, IntPtr underCursor, out string report)
    {
        report = string.Empty;

        var hitName = HitTestName(x, y, out var how, out var hitBounds, out var uiaItemIndex);
        if (string.IsNullOrEmpty(hitName))
        {
            report = how;
            return string.Empty;
        }

        var root = GetAncestor(underCursor, GA_ROOT);
        if (root == IntPtr.Zero)
            root = underCursor;

        // The desktop is a folder view as well - its icons are items like any other folder's - but it is
        // not one of ShellWindows' browser windows.
        if (IsDesktopRoot(root))
            return ReadDesktopItem(hitName, x, y, hitBounds, uiaItemIndex, out report);

        var browsers = FindShellBrowsers(out _);
        try
        {
            foreach (var browser in browsers)
            {
                if (browser.GetWindow(out var phwnd) != S_OK || !IsWindowUnderPoint(phwnd, root))
                    continue;

                var path = ReadItemPathByName(browser, hitName, x, y, hitBounds, uiaItemIndex,
                    out var items, out var folderPath, out var resolution);
                var result = string.IsNullOrEmpty(path)
                    ? $"no item called \"{hitName}\" in \"{folderPath}\""
                    : $"hit=\"{hitName}\" in \"{folderPath}\"";
                report = $"{result} ({how}, items={items}" +
                         (string.IsNullOrEmpty(resolution) ? ")" : $"; {resolution})");
                return path;
            }

            report = $"no folder view for the window under the cursor (hit=\"{hitName}\", {how})";
            return string.Empty;
        }
        finally
        {
            foreach (var browser in browsers)
                Marshal.ReleaseComObject(browser);
        }
    }

    /// <summary>
    /// Whether a shell browser is the folder window the point was over. A tabbed Explorer window hosts
    /// the view in a child shell tab window, which is the window ShellWindows reports.
    /// </summary>
    private static bool IsDesktopRoot(IntPtr root)
    {
        if (root == IntPtr.Zero)
            return false;

        var className = GetClassNameString(root);
        if (className is not ("Progman" or "WorkerW"))
            return false;

        // A WorkerW is also used for other things (the wallpaper host); the desktop one carries the
        // shell's own view.
        return FindWindowEx(root, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero;
    }

    /// <summary>
    /// v5.6.10: the item under the cursor on the desktop. The name comes from the same accessibility hit
    /// test the folder windows use, and the desktop's items are the entries of its two folders, so the
    /// name is matched against those - exact first, then by the display name an icon shows (Explorer
    /// hides known extensions, so "VScode" has to find "VScode.lnk").
    ///
    /// <para>
    /// The routes that were tried first do not belong here: asking ShellWindows for the desktop's shell
    /// browser answered only every other time (this worker is an STA that does not pump messages),
    /// <c>IShellFolder::ParseDisplayName</c> refuses the extension-less display name, and sending
    /// <c>LVM_*</c> to Explorer's list view crosses a process with pointers in the message, which hangs.
    /// Virtual desktop items (This PC and the like) have no path and are simply left to Explorer.
    /// </para>
    /// </summary>
    private static string ReadDesktopItem(string hitName, int screenX, int screenY,
        System.Windows.Rect hitBounds, int uiaItemIndex, out string report)
    {
        report = string.Empty;

        // The same matching the folder windows use: the name Explorer reports for a desktop icon is its
        // display name, which drops a known extension, and it must not be compared by "stripping the
        // extension" from both sides - that cuts a name with dots of its own at the last of them, which is
        // why a middle click on "1.234.webp" did nothing while "7.webp" worked.
        foreach (var directory in new[]
         {
             Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
             Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
         })
        {
            if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
                continue;

            try
            {
                var entries = Directory.GetFileSystemEntries(directory);
                var names = new string[entries.Length];
                for (var i = 0; i < entries.Length; i++)
                    names[i] = Path.GetFileName(entries[i]);

                var index = FindItemIndex(names, hitName);
                if (index >= 0)
                {
                    report = $"hit=\"{hitName}\" on the desktop in \"{directory}\"";
                    return ResolveShortcut(entries[index]);
                }
            }
            catch (Exception e)
            {
                Debug.WriteLine(e);
            }
        }

        // A display name can identify more than one desktop icon. In particular Explorer hides both
        // ".docx" and ".pdf", so "paper" names two different files. The desktop is hosted by the same
        // shell view as a folder, but it is not listed by ShellWindows' normal browser enumeration.
        // Ask for its desktop browser explicitly and let the folder-view item positions disambiguate it.
        var resolution = string.Empty;

        // The desktop browser registration can miss a request while Explorer is updating it. A small,
        // bounded retry avoids giving the middle click back for an otherwise resolvable display name.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var resolved = ReadDesktopItemAtPoint(hitName, screenX, screenY, hitBounds, uiaItemIndex,
                out var attemptResolution);
            if (!string.IsNullOrEmpty(attemptResolution))
                resolution = attemptResolution;

            if (!string.IsNullOrEmpty(resolved))
            {
                report = $"hit=\"{hitName}\" on the desktop" +
                         (string.IsNullOrEmpty(resolution) ? string.Empty : $"; {resolution}");
                return ResolveShortcut(resolved);
            }

            if (attempt < 2)
                System.Threading.Thread.Sleep(20);
        }

        report = $"the desktop has no unambiguously matched item called \"{hitName}\"" +
                 (string.IsNullOrEmpty(resolution) ? string.Empty : $"; {resolution}");
        return string.Empty;
    }

    private static string ReadDesktopItemAtPoint(string hitName, int screenX, int screenY,
        System.Windows.Rect hitBounds, int uiaItemIndex, out string resolution)
    {
        resolution = string.Empty;
        IShellWindows shellWindows = null;
        object desktopDispatch = null;
        IShellBrowser browser = null;
        var emptyVariant = IntPtr.Zero;

        try
        {
            shellWindows = (IShellWindows)Activator.CreateInstance(
                Type.GetTypeFromCLSID(CLSID_ShellWindows));

            emptyVariant = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(VARIANT)));
            Marshal.WriteInt16(emptyVariant, 0, 0);
            Marshal.WriteInt16(emptyVariant, 2, 0);
            Marshal.WriteInt16(emptyVariant, 4, 0);
            Marshal.WriteInt16(emptyVariant, 6, 0);
            Marshal.WriteIntPtr(emptyVariant + 8, IntPtr.Zero);
            Marshal.WriteIntPtr(emptyVariant + 16, IntPtr.Zero);

            var hr = shellWindows.FindWindowSW(emptyVariant, emptyVariant,
                SWC_DESKTOP, out _, SWFO_NEEDDISPATCH, out desktopDispatch);
            if (hr != S_OK || desktopDispatch == null)
            {
                resolution = $"the desktop shell route returned 0x{hr:X8}";
                return string.Empty;
            }

            var provider = (IServiceProvider)desktopDispatch;
            var browserIid = IID_IShellBrowser;
            hr = provider.QueryService(ref browserIid, ref browserIid, out browser);
            if (hr != S_OK || browser == null)
            {
                resolution = $"the desktop shell did not provide a folder browser (0x{hr:X8})";
                return string.Empty;
            }

            return ReadItemPathByName(browser, hitName, screenX, screenY, hitBounds, uiaItemIndex,
                out _, out _, out resolution);
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            resolution = $"the desktop shell route failed: {e.GetBaseException().Message}";
            return string.Empty;
        }
        finally
        {
            if (browser != null)
                Marshal.ReleaseComObject(browser);
            if (desktopDispatch != null)
                Marshal.ReleaseComObject(desktopDispatch);
            if (shellWindows != null)
                Marshal.ReleaseComObject(shellWindows);
            if (emptyVariant != IntPtr.Zero)
                Marshal.FreeHGlobal(emptyVariant);
        }
    }

    private static bool IsWindowUnderPoint(IntPtr browserWindow, IntPtr root)
    {
        // A shell browser with no window of its own (the desktop, or a window that is going away) must
        // not match: comparing its zero against "this window has no shell tab child" matched the
        // desktop and resolved the file in the wrong folder.
        if (browserWindow == IntPtr.Zero || root == IntPtr.Zero)
            return false;

        if (browserWindow == root)
            return true;

        var tabWindow = FindWindowEx(root, IntPtr.Zero, "ShellTabWindowClass", null);
        return tabWindow != IntPtr.Zero && tabWindow == browserWindow;
    }

    private static string ReadItemPathByName(IShellBrowser browser, string hitName, int screenX, int screenY,
        System.Windows.Rect hitBounds, int uiaItemIndex, out int itemCount, out string folderPath,
        out string resolution)
    {
        itemCount = 0;
        folderPath = string.Empty;
        resolution = string.Empty;
        IShellView view = null;

        try
        {
            if (browser.QueryActiveShellView(out view) != S_OK || view == null)
                return string.Empty;

            if (view is not IFolderView folderView)
                return string.Empty;

            if (folderView.ItemCount(SVGIO_ALLVIEW, out itemCount) != S_OK || itemCount <= 0)
                return string.Empty;

            folderPath = FolderPath(folderView);

            // Explorer can virtualize rows. A numeric AutomationId is only a hint:
            // verify the item in this view and keep position matching for collisions.
            var itemName = uiaItemIndex >= 0 && uiaItemIndex < itemCount
                ? ItemName(folderView, uiaItemIndex)
                : null;
            if (IsUniqueLocalHit(folderPath, itemName, hitName))
            {
                var candidate = ItemFileSystemPath(folderView, uiaItemIndex);
                if (string.Equals(Path.GetDirectoryName(candidate), folderPath, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(Path.GetFileName(candidate), itemName, StringComparison.OrdinalIgnoreCase))
                {
                    resolution = $"verified view item {uiaItemIndex}";
                    return candidate;
                }
            }

            var names = new string[itemCount];
            for (var i = 0; i < itemCount; i++)
                names[i] = ItemName(folderView, i);

            var index = FindItemIndex(names, hitName);
            if (index < 0)
                index = FindAmbiguousItemAtPoint(view, folderView, names, hitName, screenX, screenY,
                    hitBounds, uiaItemIndex, out resolution);

            return index < 0 ? string.Empty : ItemFileSystemPath(folderView, index);
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            return string.Empty;
        }
        finally
        {
            if (view != null)
                Marshal.ReleaseComObject(view);
        }
    }

    internal static bool IsUniqueLocalHit(string folder, string candidate, string label)
    {
        if (string.IsNullOrEmpty(folder) || !Path.IsPathFullyQualified(folder) ||
            !char.IsAsciiLetter(folder[0]) ||
            MatchItemName(candidate, label) is not (ItemNameMatch.Exact or ItemNameMatch.DisplayName))
            return false;

        try
        {
            if (new DriveInfo(folder[..1]).DriveType != DriveType.Fixed)
                return false;

            // One local directory listing avoids a cross-process Shell call per item.
            var found = false;
            foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
            {
                var name = Path.GetFileName(entry);
                if (MatchItemName(name, label) == ItemNameMatch.None)
                    continue;
                if (found || !string.Equals(name, candidate, StringComparison.OrdinalIgnoreCase))
                    return false;
                found = true;
            }

            return found;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>
    /// v6.1.3: Explorer hides known extensions, so "paper.docx" and "paper.pdf" are both reported as
    /// "paper". When the name alone cannot tell them apart, compare the mouse position with the cells the
    /// shell view reports. This keeps the press on the icon the user actually chose instead of falling
    /// back to the first file with that display name.
    /// </summary>
    private static int FindAmbiguousItemAtPoint(IShellView view, IFolderView folderView,
        IReadOnlyList<string> names, string hitName, int screenX, int screenY,
        System.Windows.Rect hitBounds, int uiaItemIndex, out string report)
    {
        report = string.Empty;

        var candidates = new List<int>();
        for (var i = 0; i < names.Count; i++)
        {
            if (MatchItemName(names[i], hitName) != ItemNameMatch.None)
                candidates.Add(i);
        }

        if (candidates.Count < 2)
            return -1;

        var screenPositions = new List<(int Index, int X, int Y)>();
        if (view.GetWindow(out var viewWindow) == S_OK && viewWindow != IntPtr.Zero)
        {
            foreach (var index in candidates)
            {
                if (TryGetItemScreenPosition(folderView, index, viewWindow, out var x, out var y))
                    screenPositions.Add((index, x, y));
            }
        }

        // Details/list views do not implement GetSpacing. The exact cell test is therefore only a fast
        // path; when spacing is unavailable, the item's accessibility rectangle and the view's item
        // positions still identify the row or icon that was pressed.
        if (screenPositions.Count == candidates.Count &&
            folderView.GetSpacing(out var spacing) == S_OK && spacing.X > 0 && spacing.Y > 0)
        {
            var inside = -1;
            foreach (var position in screenPositions)
            {
                if (screenX >= position.X && screenX < position.X + spacing.X &&
                    screenY >= position.Y && screenY < position.Y + spacing.Y)
                {
                    if (inside >= 0)
                    {
                        inside = -1;
                        break;
                    }

                    inside = position.Index;
                }
            }

            if (inside >= 0)
            {
                report = $"the ambiguous display name was resolved by its item cell to \"{names[inside]}\"";
                return inside;
            }
        }

        if (screenPositions.Count < candidates.Count)
        {
            var accessibleItem = PickAccessibilityCandidate(names, hitName, uiaItemIndex);
            if (accessibleItem >= 0)
            {
                report = "the view did not report both item positions; the ambiguous display name was " +
                         $"resolved by accessibility item {accessibleItem} to \"{names[accessibleItem]}\"";
                return accessibleItem;
            }

            report = "the view did not report the positions of both matching items, and accessibility " +
                     $"item {uiaItemIndex} could not identify one";
            return -1;
        }

        // The accessibility rectangle belongs to the item under the cursor. Item positions are stable
        // anchors for the same rows/icons, so the anchor nearest that rectangle is the pressed one.
        // A small unambiguous margin keeps an odd view from turning this into another guess.
        var boundsX = hitBounds.IsEmpty ? screenX : hitBounds.X;
        var boundsY = hitBounds.IsEmpty ? screenY : hitBounds.Y;

        var nearest = PickCandidateNearestToPoint(
            screenPositions, boundsX, boundsY,
            out var nearestDistance, out var secondDistance);
        if (nearest >= 0)
        {
            report = $"the ambiguous display name was resolved by item position to \"{names[nearest]}\" " +
                     $"(distance²={nearestDistance}/{secondDistance})";
            return nearest;
        }

        // A folder and a ZIP can share the same visible name ("附件1-4" and "附件1-4.zip").
        // Explorer's accessibility index is useful for details view rows, but it is not
        // guaranteed to use the same order as IFolderView when icons are sorted or grouped.
        // The pressed item's screen position above is the stronger identity; only use the
        // accessibility index when coordinates could not distinguish the candidates.
        var fallbackItem = PickAccessibilityCandidate(names, hitName, uiaItemIndex);
        if (fallbackItem >= 0)
        {
            report = $"the ambiguous display name was resolved by accessibility item {fallbackItem} " +
                     $"to \"{names[fallbackItem]}\" after item positions were ambiguous";
            return fallbackItem;
        }

        report = "the ambiguous display name matched, but the pressed icon/row was not unambiguous " +
                 $"(distance²={nearestDistance}/{secondDistance})";
        return -1;
    }

    /// <summary>
    /// Selects the candidate whose shell-view anchor is nearest to the accessibility bounds
    /// of the item actually pressed. A small unambiguous margin prevents an odd view from
    /// turning this into another guess.
    /// </summary>
    internal static int PickCandidateNearestToPoint(
        IReadOnlyList<(int Index, int X, int Y)> positions,
        double pointX, double pointY,
        out long nearestDistance, out long secondDistance)
    {
        var nearest = -1;
        var second = -1;
        nearestDistance = long.MaxValue;
        secondDistance = long.MaxValue;

        foreach (var position in positions)
        {
            var dx = pointX - position.X;
            var dy = pointY - position.Y;
            var distance = (long)(dx * dx + dy * dy);

            if (distance < nearestDistance)
            {
                second = nearest;
                secondDistance = nearestDistance;
                nearest = position.Index;
                nearestDistance = distance;
            }
            else if (distance < secondDistance)
            {
                second = position.Index;
                secondDistance = distance;
            }
        }

        return nearest >= 0 && second >= 0 && secondDistance - nearestDistance >= 16
            ? nearest
            : -1;
    }

    /// <summary>
    /// Resolves an ambiguous hit with Explorer's accessibility item index when the shell view cannot
    /// report enough item positions. The index is accepted only when it names one of the matching items.
    /// </summary>
    internal static int PickAccessibilityCandidate(
        IReadOnlyList<string> names, string hitName, int uiaItemIndex)
    {
        if (uiaItemIndex < 0 || uiaItemIndex >= names.Count)
            return -1;

        return MatchItemName(names[uiaItemIndex], hitName) != ItemNameMatch.None
            ? uiaItemIndex
            : -1;
    }

    private static bool TryGetItemScreenPosition(IFolderView folderView, int index, IntPtr viewWindow,
        out int screenX, out int screenY)
    {
        screenX = 0;
        screenY = 0;

        if (folderView.Item(index, out var pidl) != S_OK || pidl == IntPtr.Zero)
            return false;

        try
        {
            if (folderView.GetItemPosition(pidl, out var point) != S_OK)
                return false;

            if (!ClientToScreen(viewWindow, ref point))
                return false;

            screenX = point.X;
            screenY = point.Y;
            return true;
        }
        finally
        {
            ILFree(pidl);
        }
    }

    /// <summary>How a name reported by the accessibility layer relates to an item's name.</summary>
    internal enum ItemNameMatch
    {
        None,
        Exact,
        DisplayName,
        RowPrefix,
        TruncatedLabel,
    }

    /// <summary>
    /// v5.6.12: whether a reported name is this item, and how. Three shapes have to be recognised,
    /// because the name comes from what Explorer draws rather than from the file system:
    ///
    /// <list type="bullet">
    /// <item><description>the file name itself (extension and all) - <see cref="ItemNameMatch.Exact"/>;</description></item>
    /// <item><description>the display name, which drops a known extension - <see cref="ItemNameMatch.DisplayName"/>;</description></item>
    /// <item><description>the whole details-view row, which starts with the file name -
    /// <see cref="ItemNameMatch.RowPrefix"/>;</description></item>
    /// <item><description>a long name cut short, which is what Explorer shows for it - the label is
    /// shorter than the file name and carries an ellipsis that Explorer adds itself
    /// (<see cref="ItemNameMatch.TruncatedLabel"/>). Without this last shape, a middle click on a file
    /// with a long name did nothing at all.</description></item>
    /// </list>
    /// </summary>
    internal static ItemNameMatch MatchItemName(string itemName, string hitName)
    {
        if (string.IsNullOrEmpty(itemName) || string.IsNullOrEmpty(hitName))
            return ItemNameMatch.None;

        if (string.Equals(itemName, hitName, StringComparison.OrdinalIgnoreCase))
            return ItemNameMatch.Exact;

        // The details view reports the whole row ("img3.jpg   2026-10-07   PNG image"); the file name is
        // its first part. This has to be checked before the display name below: stripping "the extension"
        // from such a row also strips the rest of the row, so the row would otherwise look like a plain
        // display-name match.
        if (hitName.Length > itemName.Length &&
            hitName.StartsWith(itemName, StringComparison.OrdinalIgnoreCase) &&
            char.IsWhiteSpace(hitName[itemName.Length]))
        {
            return ItemNameMatch.RowPrefix;
        }

        // "photo" for "photo.jpg": Explorer hides known extensions, so the label and the file name differ
        // by the extension alone. Comparing the *item's* stem against the reported name - rather than
        // stripping the extension from both - is what makes this work for names that carry dots of their
        // own: a long name like "产品需求文档 v2.1 评审版 最终稿.png" is reported without its extension, and
        // stripping "the extension" from that report would cut it at the last dot and lose the match.
        var displayName = Path.GetFileNameWithoutExtension(itemName);
        if (string.Equals(displayName, hitName, StringComparison.OrdinalIgnoreCase))
            return ItemNameMatch.DisplayName;

        // Details rows can start with the same extensionless label for several files.
        // Keep all of those candidates so the pressed row can resolve the collision.
        if (displayName.Length > 0 && hitName.Length > displayName.Length + 1 &&
            hitName.StartsWith(displayName, StringComparison.OrdinalIgnoreCase) &&
            (hitName[displayName.Length] == '\t' ||
             (char.IsWhiteSpace(hitName[displayName.Length]) &&
              char.IsWhiteSpace(hitName[displayName.Length + 1]))))
        {
            return ItemNameMatch.RowPrefix;
        }

        var label = TrimEllipsis(hitName);
        if (label.Length >= 8 && label.Length < itemName.Length &&
            itemName.StartsWith(label, StringComparison.OrdinalIgnoreCase))
        {
            return ItemNameMatch.TruncatedLabel;
        }

        return ItemNameMatch.None;
    }

    private static string TrimEllipsis(string name)
    {
        if (name.EndsWith("...", StringComparison.Ordinal))
            return name[..^3];

        return name.EndsWith("…", StringComparison.Ordinal) ? name[..^1] : name;
    }

    /// <summary>
    /// The index of the item a reported name belongs to, or -1 when the name matches more than one item.
    /// Explorer can report one visible name for several entries: "paper.docx" and "paper.pdf" are both
    /// "paper", while a folder "attachments" and "attachments.zip" are both "attachments". Even an exact
    /// folder name is therefore ambiguous in the second case; the caller resolves it from the pressed
    /// item's screen position instead of guessing from item order.
    /// </summary>
    internal static int FindItemIndex(IReadOnlyList<string> itemNames, string hitName)
    {
        var matchedIndex = -1;
        var matchCount = 0;

        for (var i = 0; i < itemNames.Count; i++)
        {
            if (MatchItemName(itemNames[i], hitName) == ItemNameMatch.None)
                continue;

            matchedIndex = i;
            matchCount++;
        }

        return matchCount == 1 ? matchedIndex : -1;
    }

    /// <summary>
    /// The folder path of a view, for the log line and for the sanity check below.
    /// </summary>
    private static string FolderPath(IFolderView folderView)
    {
        var iid = IID_IShellItem;
        if (folderView.GetFolder(ref iid, out var folderItem) != S_OK || folderItem == IntPtr.Zero)
            return string.Empty;

        try
        {
            return ShellItemPath(folderItem);
        }
        finally
        {
            Marshal.Release(folderItem);
        }
    }

    /// <summary>
    /// v5.6.9: the item's real path.
    ///
    /// <para>
    /// The PIDL <see cref="IFolderView.Item"/> hands out is relative to the folder being shown, so
    /// asking that PIDL for a filesystem path answers a different question - it resolved "img2.jpg"
    /// against the desktop folder and produced "&lt;desktop&gt;\img2.jpg". The item is therefore built
    /// against its folder with <c>SHCreateItemWithParent</c>, which is what that API is for.
    /// </para>
    /// </summary>
    private static string ItemFileSystemPath(IFolderView folderView, int index)
    {
        if (folderView.Item(index, out var pidl) != S_OK || pidl == IntPtr.Zero)
            return string.Empty;

        try
        {
            var folderIid = IID_IShellFolder;
            if (folderView.GetFolder(ref folderIid, out var shellFolder) != S_OK || shellFolder == IntPtr.Zero)
                return string.Empty;

            try
            {
                var itemIid = IID_IShellItem;
                if (SHCreateItemWithParent(IntPtr.Zero, shellFolder, pidl, ref itemIid, out var item) != S_OK ||
                    item == IntPtr.Zero)
                {
                    return string.Empty;
                }

                try
                {
                    return ShellItemPath(item);
                }
                finally
                {
                    Marshal.Release(item);
                }
            }
            finally
            {
                Marshal.Release(shellFolder);
            }
        }
        finally
        {
            ILFree(pidl);
        }
    }

    private static string ShellItemPath(IntPtr shellItem)
    {
        IShellItem item = null;
        try
        {
            item = (IShellItem)Marshal.GetObjectForIUnknown(shellItem);
            if (item.GetDisplayName(SIGDN_FILESYSPATH, out var path) != S_OK || string.IsNullOrEmpty(path))
                return string.Empty;

            // A shortcut is previewed through its target, the same as the Space key does with a selection.
            return ResolveShortcut(path);
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
            return string.Empty;
        }
        finally
        {
            // The caller owns the original pointer. Release only our wrapper here.
            if (item != null)
                Marshal.ReleaseComObject(item);
        }
    }

    /// <summary>
    /// The accessible name of whatever is under a screen point: UI Automation first (the interface
    /// Windows 11's Explorer implements natively), MSAA second. Only the name is taken from here - the
    /// shell view remains the source of the path.
    /// </summary>
    private static string HitTestName(int x, int y, out string how, out System.Windows.Rect bounds,
        out int uiaItemIndex)
    {
        var name = HitTestNameViaUia(x, y, out how, out bounds, out uiaItemIndex);
        if (!string.IsNullOrEmpty(name))
            return name;

        bounds = System.Windows.Rect.Empty;
        uiaItemIndex = -1;
        var msaaName = HitTestNameViaMsaa(x, y, out var msaaHow);
        how = $"{how}; {msaaHow}";
        return msaaName;
    }

    private static string HitTestNameViaUia(int x, int y, out string how,
        out System.Windows.Rect bounds, out int itemIndex)
    {
        bounds = System.Windows.Rect.Empty;
        itemIndex = -1;

        try
        {
            var element = System.Windows.Automation.AutomationElement.FromPoint(new System.Windows.Point(x, y));
            if (element == null)
            {
                how = "uia: nothing at the point";
                return string.Empty;
            }

            var name = string.Empty;
            var controlType = string.Empty;

            // The element under the cursor is usually the item's caption or a cell inside it; the list
            // item above it carries the name of the file.
            for (var level = 0; level < 6 && element != null; level++)
            {
                var currentName = element.Current.Name;
                var currentType = element.Current.ControlType;
                if (currentType != null)
                    controlType = currentType.ProgrammaticName;

                if (!string.IsNullOrEmpty(currentName))
                {
                    name = currentName;
                    bounds = element.Current.BoundingRectangle;
                    if (currentType == System.Windows.Automation.ControlType.ListItem)
                    {
                        itemIndex = ReadUiaListItemIndex(element);
                        break;
                    }
                }

                element = System.Windows.Automation.TreeWalker.ControlViewWalker.GetParent(element);
            }

            how = $"uia: {controlType} name=\"{name}\"" +
                  (bounds.IsEmpty
                      ? string.Empty
                      : $" at={bounds.X:0},{bounds.Y:0} {bounds.Width:0}x{bounds.Height:0}") +
                  (itemIndex >= 0 ? $", item={itemIndex}" : string.Empty);
            return name;
        }
        catch (Exception e)
        {
            how = $"uia failed: {e.Message}";
            return string.Empty;
        }
    }

    /// <summary>
    /// Prefer Explorer's numeric item ID over an ordinal among visible rows. Both
    /// are hints that must be checked against the Shell view before use.
    /// </summary>
    private static int ReadUiaListItemIndex(System.Windows.Automation.AutomationElement item)
    {
        try
        {
            if (int.TryParse(item.Current.AutomationId, out var index) && index >= 0)
                return index;

            var walker = System.Windows.Automation.TreeWalker.ControlViewWalker;
            var container = walker.GetParent(item);

            // A grouped view wraps rows in group elements; the List/DataGrid above them is the stable
            // container. Five levels is enough for Explorer's current tree and stops on a broken tree.
            for (var level = 0; level < 5 && container != null; level++)
            {
                var type = container.Current.ControlType;
                if (type == System.Windows.Automation.ControlType.List ||
                    type == System.Windows.Automation.ControlType.DataGrid ||
                    type == System.Windows.Automation.ControlType.Tree)
                    break;

                container = walker.GetParent(container);
            }

            if (container == null)
                return -1;

            var condition = new System.Windows.Automation.PropertyCondition(
                System.Windows.Automation.AutomationElement.ControlTypeProperty,
                System.Windows.Automation.ControlType.ListItem);
            var items = container.FindAll(System.Windows.Automation.TreeScope.Children, condition);
            if (items.Count == 0)
                items = container.FindAll(System.Windows.Automation.TreeScope.Descendants, condition);

            var target = item.GetRuntimeId();
            for (var i = 0; i < items.Count; i++)
            {
                var candidate = items[i];
                if (System.Linq.Enumerable.SequenceEqual(candidate.GetRuntimeId(), target))
                    return i;
            }
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
        }

        return -1;
    }

    private static string HitTestNameViaMsaa(int x, int y, out string how)
    {
        how = "msaa: unavailable";

        try
        {
            var point = new POINT { X = x, Y = y };
            object child = null;
            if (AccessibleObjectFromPoint(point, out var accessibleObject, ref child) != S_OK ||
                accessibleObject is not Accessibility.IAccessible accessible)
            {
                how = "msaa: nothing at the point";
                return string.Empty;
            }

            for (var level = 0; level < 4 && accessible != null; level++)
            {
                var childId = level == 0 ? child : 0;
                var name = AccessibleName(accessible, childId);
                if (!string.IsNullOrEmpty(name))
                {
                    how = $"msaa: role={AccessibleRole(accessible, childId)} name=\"{name}\"";
                    return name;
                }

                accessible = AccessibleParent(accessible);
            }

            how = "msaa: no name";
            return string.Empty;
        }
        catch (Exception e)
        {
            how = $"msaa failed: {e.Message}";
            return string.Empty;
        }
    }

    private static string AccessibleName(Accessibility.IAccessible accessible, object child)
    {
        try
        {
            return accessible.get_accName(child) ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static string AccessibleRole(Accessibility.IAccessible accessible, object child)
    {
        try
        {
            return accessible.get_accRole(child)?.ToString() ?? string.Empty;
        }
        catch
        {
            return string.Empty;
        }
    }

    private static Accessibility.IAccessible AccessibleParent(Accessibility.IAccessible accessible)
    {
        try
        {
            return accessible.accParent as Accessibility.IAccessible;
        }
        catch
        {
            return null;
        }
    }

    private static string ReadSelectionCore()
    {
        return GetFocusedWindowType() switch
        {
            FocusedWindowType.Desktop => GetSelectionFromDesktop(),
            FocusedWindowType.Explorer => GetSelectionFromExplorer(),
            _ => string.Empty,
        };
    }

    private static string GetSelectionFromExplorer()
    {
        var shellWindowsType = Type.GetTypeFromCLSID(CLSID_ShellWindows);
        if (shellWindowsType == null)
            return string.Empty;

        dynamic shellWindows = Activator.CreateInstance(shellWindowsType);
        try
        {
            var count = (int)shellWindows.Count;

            var foreground = GetForegroundWindow();
            var tabWindow = FindWindowEx(foreground, IntPtr.Zero, "ShellTabWindowClass", null);

            for (var i = 0; i < count; i++)
            {
                try
                {
                    var browser = GetWindowBrowser((object)shellWindows.Item(i));
                    if (browser == null)
                        continue;

                    try
                    {
                        if (browser.GetWindow(out var phwnd) != S_OK)
                            continue;

                        if (phwnd == foreground || (tabWindow != IntPtr.Zero && tabWindow == phwnd))
                        {
                            var selection = GetSelectedInternal(browser);
                            if (!string.IsNullOrEmpty(selection))
                                return selection;
                        }
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(browser);
                    }
                }
                catch (Exception e)
                {
                    Debug.WriteLine(e);
                }
            }
        }
        finally
        {
            Marshal.ReleaseComObject(shellWindows);
        }

        return string.Empty;
    }

    private static string GetSelectionFromDesktop()
    {
        // v1.2.6: get the desktop folder view via IShellWindows.FindWindowSW
        // (the same route the original native code used). VARIANT-byref params
        // are passed as raw IntPtr pointing at manually allocated VT_EMPTY
        // VARIANTs; the interface must be declared as dual for the vtable to be
        // aligned (InterfaceIsIUnknown crashes on .NET Core here).
        var selection = GetSelectionFromDesktopViaShell();
        if (!string.IsNullOrEmpty(selection))
            return selection;

        // Fallback: read the desktop list view directly.
        return GetSelectionFromDesktopListView();
    }

    private static string GetSelectionFromDesktopViaShell()
    {
        var shellWindows = (IShellWindows)Activator.CreateInstance(
            Type.GetTypeFromCLSID(CLSID_ShellWindows));

        var emptyVariant = IntPtr.Zero;
        try
        {
            emptyVariant = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(VARIANT)));
            // vt = VT_EMPTY, everything else zero.
            Marshal.WriteInt16(emptyVariant, 0, 0);
            Marshal.WriteInt16(emptyVariant, 2, 0);
            Marshal.WriteInt16(emptyVariant, 4, 0);
            Marshal.WriteInt16(emptyVariant, 6, 0);
            Marshal.WriteIntPtr(emptyVariant + 8, IntPtr.Zero);
            Marshal.WriteIntPtr(emptyVariant + 16, IntPtr.Zero);

            var hr = shellWindows.FindWindowSW(emptyVariant, emptyVariant,
                SWC_DESKTOP, out var hwnd, SWFO_NEEDDISPATCH, out var disp);
            if (hr != S_OK || disp == null)
                return string.Empty;

            try
            {
                var provider = (IServiceProvider)disp;
                var browserIid = IID_IShellBrowser;
                if (provider.QueryService(ref browserIid, ref browserIid, out var browser) != S_OK || browser == null)
                    return string.Empty;

                try
                {
                    return GetSelectedInternal(browser);
                }
                finally
                {
                    Marshal.ReleaseComObject(browser);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(disp);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(emptyVariant);
            Marshal.ReleaseComObject(shellWindows);
        }
    }

    private static string GetSelectionFromDesktopListView()
    {
        var progman = FindWindow("Progman", null);
        if (progman == IntPtr.Zero)
            progman = FindWindow("WorkerW", null);

        var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView == IntPtr.Zero)
            return string.Empty;

        var listView = FindWindowEx(defView, IntPtr.Zero, "SysListView32", null);
        if (listView == IntPtr.Zero)
            return string.Empty;

        var selectedIndex = SendMessage(listView, LVM_GETNEXTITEM, (IntPtr)(-1), (IntPtr)LVNI_SELECTED);
        if (selectedIndex.ToInt64() < 0)
            return string.Empty;

        var buffer = new StringBuilder(MaxPath);
        var item = new LVITEM
        {
            iSubItem = 0,
            cchTextMax = buffer.Capacity,
            pszText = buffer,
        };
        SendMessage(listView, LVM_GETITEMTEXT, selectedIndex, ref item);

        var name = buffer.ToString();
        if (string.IsNullOrEmpty(name))
            return string.Empty;

        var fullPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name);

        return File.Exists(fullPath) || Directory.Exists(fullPath)
            ? ResolveShortcut(fullPath)
            : fullPath;
    }

    private static string GetSelectedInternal(IShellBrowser browser)
    {
        var hrShellView = browser.QueryActiveShellView(out var view);
        if (hrShellView != S_OK || view == null)
            return string.Empty;

        try
        {
            var dataObjectIid = IID_IDataObject;
            var hrItemObject = view.GetItemObject(SVGIO_SELECTION, ref dataObjectIid, out var dataObject);
            if (hrItemObject != S_OK || dataObject == null)
                return string.Empty;

            try
            {
                return ReadFirstFileFromDataObject(dataObject);
            }
            finally
            {
                Marshal.ReleaseComObject(dataObject);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(view);
        }
    }

    private static string ReadFirstFileFromDataObject(IDataObject dataObject)
    {
        var format = new FORMATETC
        {
            cfFormat = CF_HDROP,
            ptd = IntPtr.Zero,
            dwAspect = (DVASPECT)DVASPECT_CONTENT,
            lindex = -1,
            tymed = (TYMED)TYMED_HGLOBAL,
        };

        STGMEDIUM medium;
        try
        {
            dataObject.GetData(ref format, out medium);
        }
        catch (Exception)
        {
            return string.Empty;
        }

        try
        {
            if ((int)medium.tymed != TYMED_HGLOBAL || medium.unionmember == IntPtr.Zero)
                return string.Empty;

            var fileCount = DragQueryFile(medium.unionmember, 0xFFFFFFFF, null, 0);
            if (fileCount < 1)
                return string.Empty;

            var path = new StringBuilder(MaxPath);
            if (DragQueryFile(medium.unionmember, 0, path, path.Capacity) <= 0)
                return string.Empty;

            var longPath = new StringBuilder(MaxPath);
            GetLongPathName(path.ToString(), longPath, longPath.Capacity);
            return longPath.ToString();
        }
        finally
        {
            ReleaseStgMedium(ref medium);
        }
    }

    private static string ResolveShortcut(string path)
    {
        if (string.IsNullOrEmpty(path))
            return path;

        if (!string.Equals(Path.GetExtension(path), ".lnk", StringComparison.OrdinalIgnoreCase))
            return path;

        var link = new ShellLink();
        try
        {
            ((IPersistFile)link).Load(path, 0);
            var sb = new StringBuilder(MaxPath);
            ((IShellLinkW)link).GetPath(sb, sb.Capacity, out _, 0);
            return sb.Length == 0 ? path : sb.ToString();
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    // ---- helpers ----------------------------------------------------------

    private static bool IsExplorerSearchBoxFocused(IntPtr focus) =>
        focus != IntPtr.Zero && GetClassNameString(focus) == "Windows.UI.Core.CoreWindow";

    private static string GetClassNameString(IntPtr hwnd)
    {
        var buffer = new char[256];
        if (GetClassName(hwnd, buffer, buffer.Length) <= 0)
            return string.Empty;
        return new string(buffer).TrimEnd('\0');
    }

    // ---- P/Invoke ---------------------------------------------------------

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    /// <summary>v5.6.9: the root window of a window, so a child under the cursor can be matched to its
    /// folder window.</summary>
    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint gaFlags);

    private const uint GA_ROOT = 2;

    /// <summary>v5.6.9: the accessible object under a screen point, the input to the middle-click
    /// hit test (UI Automation is tried first).</summary>
    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromPoint(POINT ptScreen,
        [MarshalAs(UnmanagedType.Interface)] out object ppacc,
        [In, Out, MarshalAs(UnmanagedType.Struct)] ref object pvarChild);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr hWnd, [Out] char[] lpClassName, int nMaxCount);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

    /// <summary>
    /// v6.1.3: the view's item positions are relative to its client area; the accessibility rectangle
    /// and the mouse's screen point use desktop coordinates.
    /// </summary>
    [DllImport("user32.dll")]
    private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetLongPathName(string lpszShortPath, StringBuilder lpszLongPath, int cchBuffer);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int DragQueryFile(IntPtr hDrop, uint iFile, StringBuilder lpszFile, int cch);

    [DllImport("ole32.dll")]
    private static extern void ReleaseStgMedium(ref STGMEDIUM pmedium);

    private const uint LVM_GETNEXTITEM = 0x100C;
    private const uint LVM_GETITEMTEXT = 0x1073;
    private const int LVNI_SELECTED = 0x0002;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, IntPtr wParam, ref LVITEM lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct LVITEM
    {
        public uint mask;
        public int iItem;
        public int iSubItem;
        public uint state;
        public uint stateMask;
        public StringBuilder pszText;
        public int cchTextMax;
        public int iImage;
        public IntPtr lParam;
        public int iIndent;
        public int iGroupId;
        public uint cColumns;
        public IntPtr puColumns;
        public IntPtr piColFmt;
        public int iGroup;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize;
        public int flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public RECT rcCaret;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct VARIANT
    {
        public ushort vt;
        public ushort wReserved1;
        public ushort wReserved2;
        public ushort wReserved3;
        public IntPtr data1;
        public IntPtr data2;
    }

    // ---- Shell COM interfaces ---------------------------------------------

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85")]
    [InterfaceType(ComInterfaceType.InterfaceIsDual)]
    private interface IShellWindows
    {
        // IShellWindows is a dual interface. The methods are declared in vtable
        // order (IUnknown + IDispatch are implicit for dual), and VARIANT-byref
        // parameters are raw IntPtr to avoid .NET Core's broken marshaling.
        [DispId(1), PreserveSig] int get_Count(out int count);

        [DispId(2), PreserveSig]
        int Item([In, MarshalAs(UnmanagedType.Struct)] object index,
            [Out, MarshalAs(UnmanagedType.IDispatch)] out object pDisp);

        [DispId(3), PreserveSig] int _NewEnum(out IntPtr ppunk);

        [DispId(4), PreserveSig]
        int Register([In, MarshalAs(UnmanagedType.IDispatch)] object pid, int hwnd, int swClass,
            out int plCookie);

        [DispId(5), PreserveSig]
        int RegisterPending(int lThreadId, IntPtr pvarloc, IntPtr pvarlocRoot, int swClass,
            out int plCookie);

        [DispId(6), PreserveSig] int Revoke(int lCookie);

        [DispId(7), PreserveSig] int OnNavigate(int lCookie, IntPtr pvarLoc);

        [DispId(8), PreserveSig] int OnActivated(int lCookie, IntPtr fActive);

        [DispId(9), PreserveSig]
        int FindWindowSW(IntPtr pvarLoc, IntPtr pvarLocRoot, int swClass, out int phwnd,
            int swfwOptions, [MarshalAs(UnmanagedType.IDispatch)] out object ppdispOut);

        [DispId(10), PreserveSig]
        int OnCreated(int lCookie, [In, MarshalAs(UnmanagedType.IUnknown)] object punk);

        [DispId(11), PreserveSig] int ProcessAttachDetach(int fAttach);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid guidService, ref Guid riid, out IShellBrowser ppvObject);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellBrowser
    {
        // IOleWindow
        [PreserveSig] int GetWindow(out IntPtr phwnd);

        [PreserveSig] int ContextSensitiveHelp(int fEnterMode);

        // IShellBrowser
        [PreserveSig] int InsertMenusSB(IntPtr hmenuShared, IntPtr lpMenuWidths);

        [PreserveSig] int SetMenuSB(IntPtr hmenuShared, IntPtr holemenu, IntPtr hwndActiveObject);

        [PreserveSig] int RemoveMenusSB(IntPtr hmenuShared);

        [PreserveSig] int SetStatusTextSB(IntPtr pszStatusText);

        [PreserveSig] int EnableModelessSB(int fEnable);

        [PreserveSig] int TranslateAcceleratorSB(IntPtr pmsg, ushort wID);

        [PreserveSig] int BrowseObject(IntPtr pidl, uint wFlags);

        [PreserveSig] int GetViewStateStream(uint grfMode, out IntPtr ppstm);

        [PreserveSig] int GetControlWindow(uint id, out IntPtr phwnd);

        [PreserveSig]
        int SendControlMsg(uint id, uint uMsg, IntPtr wParam, IntPtr lParam, out IntPtr pret);

        [PreserveSig] int QueryActiveShellView(out IShellView ppshv);

        [PreserveSig] int OnViewWindowActive(IntPtr pshv);

        [PreserveSig] int SetToolbarItems(IntPtr lpButtons, uint nButtons, uint uFlags);
    }

    [ComImport, Guid("000214E3-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellView
    {
        // IOleWindow
        [PreserveSig] int GetWindow(out IntPtr phwnd);

        [PreserveSig] int ContextSensitiveHelp(int fEnterMode);

        // IShellView
        [PreserveSig] int TranslateAccelerator(IntPtr pmsg);

        [PreserveSig] int EnableModeless(int fEnable);

        [PreserveSig] int UIActivate(uint uState);

        [PreserveSig] int Refresh();

        [PreserveSig]
        int CreateViewWindow(IntPtr psb, IntPtr psvPrev, uint dwFlags, IntPtr prcView, out IntPtr phwnd);

        [PreserveSig] int DestroyViewWindow();

        [PreserveSig] int GetCurrentInfo(out IntPtr pvi);

        [PreserveSig] int AddPropertySheetPages(uint dwReserved, IntPtr pfn, IntPtr lparam);

        [PreserveSig] int SaveViewState();

        [PreserveSig] int SelectItem(IntPtr pidlItem, uint uFlags);

        [PreserveSig] int GetItemObject(uint uItem, ref Guid riid, out IDataObject ppv);
    }

    /// <summary>
    /// v5.6.9: an item of the shell, used to turn the folder-relative PIDL that the folder view hands
    /// out into a real path (see ItemFileSystemPath).
    /// </summary>
    [ComImport, Guid("000214E6-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellFolder
    {
        // Only ParseDisplayName is used; it is the first method after IUnknown, so the vtable slot is
        // right without declaring the rest of IShellFolder.
        [PreserveSig]
        int ParseDisplayName(IntPtr hwnd, IntPtr pbc, [MarshalAs(UnmanagedType.LPWStr)] string pszDisplayName,
            out uint pchEaten, out IntPtr ppidl, uint[] pdwAttributes);
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);

        [PreserveSig] int GetParent(out IntPtr ppsi);

        [PreserveSig] int GetDisplayName(int sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);

        [PreserveSig] int GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);

        [PreserveSig] int Compare(IntPtr psi, uint hint, out int piOrder);
    }

    /// <summary>
    /// v5.6.6: the view of a folder as Explorer shows it - the item order here is the order on
    /// screen (the user's sort included), which is what "the next file" has to mean. The
    /// declarations, and the fact that an <see cref="IShellView"/> can be queried for this
    /// interface, come from Scripts/probe-explorer-selection.ps1, which validated both.
    /// </summary>
    [ComImport, Guid("cde725b0-ccc9-4519-917e-325d72fab4ce")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFolderView
    {
        [PreserveSig] int GetCurrentViewMode(out uint pViewMode);

        [PreserveSig] int SetCurrentViewMode(uint viewMode);

        [PreserveSig] int GetFolder(ref Guid riid, out IntPtr ppv);

        [PreserveSig] int Item(int iItemIndex, out IntPtr ppidl);

        [PreserveSig] int ItemCount(uint uFlags, out int pcItems);

        [PreserveSig] int Items(uint uFlags, ref Guid riid, out IntPtr ppv);

        [PreserveSig] int GetSelectionMarkedItem(out int piItem);

        [PreserveSig] int GetFocusedItem(out int piItem);

        [PreserveSig] int GetItemPosition(IntPtr pidl, out POINT ppt);

        [PreserveSig] int GetSpacing(out POINT ppt);

        [PreserveSig] int GetDefaultSpacing(out POINT ppt);

        [PreserveSig] int GetAutoArrange();

        [PreserveSig] int SelectItem(int iItemIndex, uint dwFlags);

        [PreserveSig] int SelectAndPositionItems(uint cidl, IntPtr apidl, IntPtr apt, uint dwFlags);
    }
}
