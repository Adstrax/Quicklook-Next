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

using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace QuickLookNext.NativeMethods;

/// <summary>
/// Registers the process identity used by taskbar grouping and the Windows
/// system media flyout. Register before the first application window is created.
/// </summary>
internal static class AppUserModel
{
    private static readonly PropertyKey AppUserModelIdKey = new()
    {
        FormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
        PropertyId = 5
    };

    public static void Register(string appUserModelId, string displayName)
    {
        if (string.IsNullOrWhiteSpace(appUserModelId) ||
            appUserModelId.Length >= 128 ||
            appUserModelId.IndexOf(' ') >= 0)
        {
            throw new ArgumentException(
                "AppUserModelID must be shorter than 128 characters and cannot contain spaces.",
                nameof(appUserModelId));
        }

        if (string.IsNullOrWhiteSpace(displayName) ||
            displayName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
        {
            throw new ArgumentException("Display name must be a valid file name.", nameof(displayName));
        }

        var shortcutPath = RegisterShortcut(appUserModelId, displayName, out var shortcutExisted);
        var hr = SetCurrentProcessExplicitAppUserModelID(appUserModelId);
        if (hr < 0)
            Marshal.ThrowExceptionForHR(hr);

        NotifyShell(shortcutPath, shortcutExisted ? SHCNE_UPDATEITEM : SHCNE_CREATE);
    }

    private static string RegisterShortcut(string appUserModelId, string displayName, out bool shortcutExisted)
    {
        var module = Process.GetCurrentProcess().MainModule;
        var exePath = module?.FileName;
        if (string.IsNullOrEmpty(exePath))
            throw new InvalidOperationException("The current process has no executable path.");

        var shortcutPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Programs),
            displayName + ".lnk");
        shortcutExisted = File.Exists(shortcutPath);
        Directory.CreateDirectory(Path.GetDirectoryName(shortcutPath));

        var shellLink = (IShellLinkW)new ShellLink();
        try
        {
            shellLink.SetPath(exePath);
            shellLink.SetWorkingDirectory(Path.GetDirectoryName(exePath));
            shellLink.SetDescription(displayName);
            shellLink.SetIconLocation(exePath, 0);

            var store = (IPropertyStore)shellLink;
            var key = AppUserModelIdKey;
            var value = PropVariant.FromString(appUserModelId);
            try
            {
                store.SetValue(ref key, ref value);
                store.Commit();
            }
            finally
            {
                PropVariantClear(ref value);
            }

            ((IPersistFile)shellLink).Save(shortcutPath, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(shellLink);
        }

        return shortcutPath;
    }

    private static void NotifyShell(string shortcutPath, int eventId)
    {
        var path = Marshal.StringToCoTaskMemUni(shortcutPath);
        try
        {
            SHChangeNotify(eventId, SHCNF_PATHW | SHCNF_FLUSHNOWAIT, path, IntPtr.Zero);
        }
        finally
        {
            Marshal.FreeCoTaskMem(path);
        }
    }

    private const int SHCNE_CREATE = 0x00000002;
    private const int SHCNE_UPDATEITEM = 0x00002000;
    private const uint SHCNF_PATHW = 0x0005;
    private const uint SHCNF_FLUSHNOWAIT = 0x2000;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(ref PropVariant variant);

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        private const ushort VtLpWstr = 31;

        [FieldOffset(0)]
        public ushort VariantType;

        [FieldOffset(8)]
        public IntPtr Value;

        public static PropVariant FromString(string value)
        {
            return new PropVariant
            {
                VariantType = VtLpWstr,
                Value = Marshal.StringToCoTaskMemUni(value)
            };
        }
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class ShellLink
    {
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        public void GetPath(IntPtr file, int fileCapacity, IntPtr findData, int flags);

        public void GetIDList(out IntPtr idList);

        public void SetIDList(IntPtr idList);

        public void GetDescription(IntPtr name, int nameCapacity);

        public void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);

        public void GetWorkingDirectory(IntPtr directory, int directoryCapacity);

        public void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);

        public void GetArguments(IntPtr arguments, int argumentsCapacity);

        public void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);

        public void GetHotkey(out short hotkey);

        public void SetHotkey(short hotkey);

        public void GetShowCmd(out int showCommand);

        public void SetShowCmd(int showCommand);

        public void GetIconLocation(IntPtr iconPath, int iconPathCapacity, out int iconIndex);

        public void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int iconIndex);

        public void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string relativePath, int reserved);

        public void Resolve(IntPtr window, int flags);

        public void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        public uint GetCount();

        public PropertyKey GetAt(uint index);

        public void GetValue(ref PropertyKey key, out PropVariant value);

        public void SetValue(ref PropertyKey key, ref PropVariant value);

        public void Commit();
    }
}
