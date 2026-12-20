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
    private long _completedViewVersion;

    // Build a snapshot only for the currently displayed plugin. A switch can
    // invalidate a queued View before its menu commands have been initialized.
    private void AppendPluginCommands(List<TrayMenuEntry> entries)
    {
        if (Plugin == null || !_showGate.IsCurrent(_completedViewVersion))
            return;

        var active = Plugin.ToString();
        var plugins = PluginManager.GetInstance().GetLoadedPluginsSnapshot()
            .DistinctBy(p => p.ToString()).OrderBy(p => p.Priority);
        foreach (var plugin in plugins)
        {
            try
            {
                var items = plugin.ToString() == active
                    ? (Plugin as IMoreMenu)?.MenuItems
                    : (plugin as IMoreMenuExtended)?.MenuItems;
                if (items != null)
                    AddPluginMoreMenu(entries, items);
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
        }
    }

    private static void AddPluginMoreMenu(List<TrayMenuEntry> entries, IEnumerable<IMenuItem> moreMenu)
    {
        foreach (IMenuItem item in moreMenu)
        {
            if (item is null) continue;

            if (item.IsSeparator)
            {
                entries.Add(TrayMenuEntry.Separator);
                continue;
            }

            if (!item.IsVisible)
                continue;

            var command = item.Command;
            var parameter = item.CommandParameter;

            entries.Add(new TrayMenuEntry
            {
                Header = item.Header?.ToString(),
                Icon = ResolveMenuIcon(item.Icon),
                IsEnabled = item.IsEnabled,
                ToolTip = item.ToolTip,
                Command = () =>
                {
                    if (command?.CanExecute(parameter) == true)
                        command.Execute(parameter);
                },
            });
        }
    }

    private static object ResolveMenuIcon(object icon)
    {
        return icon is string or ImageSource or FrameworkElement ? icon : null;
    }

    private List<TrayMenuEntry> BuildMoreMenuEntries()
    {
        var entries = new List<TrayMenuEntry>
        {
            new()
            {
                Header = TranslationHelper.Get("MW_Reload"),
                Icon = FontSymbols.Refresh,
                Command = () => ViewWindowManager.GetInstance().ReloadPreview(),
            },
            new()
            {
                Header = TranslationHelper.Get("InfoPanelMoreItem_CopyAsPath"),
                Icon = FontSymbols.Copy,
                Command = CopyPathToClipboard,
            },
            // v5.0.4: the custom size is remembered now, so there has to be a way back to
            // the size the current plugin asks for.
            new()
            {
                Header = TranslationHelper.Get("MW_ResetWindowSize", failsafe: "Reset window size"),
                Icon = FontSymbols.FitPage,
                Command = ResetWindowSize,
            },
        };

        var builtInCount = entries.Count;
        AppendPluginCommands(entries);
        if (entries.Count > builtInCount)
            entries.Insert(builtInCount, TrayMenuEntry.Separator);

        return entries;
    }

    /// <summary>
    /// v5.0.4: drops the remembered custom size and goes back to the size the current plugin
    /// asks for (the More menu's "Reset window size" entry).
    /// </summary>
    private void ResetWindowSize()
    {
        _customWindowSize = Size.Empty;

        var target = ComputeWindowSize(clampToDesktop: true);

        PositionWindow(target);
    }

    private void CopyPathToClipboard()
    {
        try
        {
            Clipboard.SetText($"\"{(_path.Length >= 260 ? @"\\?\" + _path : _path)}\"");
            Toast.Success(TranslationHelper.Get("InfoPanelMoreItem_CopySucc"));
        }
        catch (Exception e)
        {
            Debug.WriteLine(e);
        }
    }

    private void ToggleMoreMenu()
    {
        if (TrayMenuWindow.IsOpen)
        {
            TrayMenuWindow.CloseCurrentMenu();
            return;
        }

        ShowMoreMenu();
    }

    private void ShowMoreMenu()
    {
        TrayMenuWindow.ShowMenu(BuildMoreMenuEntries(), CurrentTheme == Themes.Dark, buttonMore);
    }

    internal void ShowMoreMenuForTest()
    {
        TrayMenuWindow.ShowMenu(BuildMoreMenuEntries(), CurrentTheme == Themes.Dark, buttonMore, autoCloseMs: 3000);
    }
}
