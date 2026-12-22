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
using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Controls;

namespace QuickLook.Plugin.InfoPanel;

public partial class InfoPanel : UserControl
{
    private volatile bool _stop;

    public InfoPanel()
    {
        InitializeComponent();

        dateModifiedTitle.Text = TranslationHelper.Get("InfoPanel_DateModifiedLabel");
        sizeTitle.Text = TranslationHelper.Get("InfoPanel_SizeLabel");
        numberTitle.Text = TranslationHelper.Get("InfoPanel_NumberLabel");
    }

    public bool Stop
    {
        set => _stop = value;
        get => _stop;
    }

    public void DisplayInfo(string path)
    {
        _ = Task.Run(() =>
        {
            var scale = DisplayDeviceHelper.GetCurrentScaleFactor();

            var icon =
                WindowsThumbnailProvider.GetThumbnail(path,
                    (int)(128 * scale.Horizontal),
                    (int)(128 * scale.Vertical),
                    ThumbnailOptions.ScaleUp);

            var source = icon?.ToBitmapSource();
            icon?.Dispose();

            Dispatcher.BeginInvoke(new Action(() => image.Source = source));
        });

        var name = Path.GetFileName(path);
        filename.Text = string.IsNullOrEmpty(name) ? path : name;

        var lastModified = File.GetLastWriteTime(path);
        var dateTimeFormat = CultureInfo.CurrentCulture.DateTimeFormat;
        modDate.Text = string.Join(" ",
            lastModified.ToString(dateTimeFormat.ShortDatePattern, CultureInfo.CurrentCulture),
            lastModified.ToString(dateTimeFormat.ShortTimePattern, CultureInfo.CurrentCulture));

        Stop = false;

        _ = Task.Run(() =>
        {
            if (File.Exists(path))
            {
                var size = new FileInfo(path).Length;

                Dispatcher.Invoke(() =>
                {
                    totalSize.Text = size.ToPrettySize(2);
                    itemCount.Text = string.Format(
                        TranslationHelper.Get("InfoPanel_File"), 1);
                });
            }
            else if (Path.GetPathRoot(path) == path) // is this a drive?
            {
                FileHelper.GetDriveSpace(path, out var totalSpace, out var totalFreeSpace);

                Dispatcher.Invoke(() =>
                {
                    totalSize.Text = string.Format(
                        TranslationHelper.Get("InfoPanel_DriveSize"),
                        totalSpace.ToPrettySize(2),
                        totalFreeSpace.ToPrettySize(2));
                    numberLine.Visibility = System.Windows.Visibility.Collapsed;
                });
            }
            else if (Directory.Exists(path))
            {
                bool parallel = Path.IsPathFullyQualified(path)
                    && !path.StartsWith(@"\\") && new DriveInfo(Path.GetPathRoot(path)).DriveType == DriveType.Fixed;
                var (totalDirsL, totalFilesL, totalSizeL) = FolderScan.Count(path, () => Stop,
                    parallel);

                if (!Stop)
                    Dispatcher.Invoke(() =>
                    {
                        if (Stop) return;
                        string t;
                        var folders = totalDirsL == 0
                            ? string.Empty
                            : string.Format(TranslationHelper.Get(
                                totalDirsL == 1 ? "InfoPanel_Folder" : "InfoPanel_Folders"), totalDirsL);
                        var files = totalFilesL == 0
                            ? string.Empty
                            : string.Format(TranslationHelper.Get(
                                totalFilesL == 1 ? "InfoPanel_File" : "InfoPanel_Files"), totalFilesL);

                        if (!string.IsNullOrEmpty(folders) && !string.IsNullOrEmpty(files))
                            t = $"{folders} · {files}";
                        else if (string.IsNullOrEmpty(folders) && string.IsNullOrEmpty(files))
                            t = string.Empty;
                        else
                            t = folders + files;

                        totalSize.Text = totalSizeL.ToPrettySize(2);
                        itemCount.Text = t;
                        if (QuickLookNext.App.IsTimingEnabled)
                            QuickLookNext.App.RecordPreviewPhase(
                                $"folder-ready-managed-{totalDirsL}-{totalFilesL}-{totalSizeL}", path);
                    });
            }
        });
    }
}
