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
using System.Collections.Generic;

namespace QuickLook.Common.Plugin;

/// <summary>Shared by the host and video viewer so deferred loading cannot change media detection.</summary>
public static class MediaPreviewRouting
{
    public static bool IsNonMedia(string extension) => NonMediaExtensions.Contains(extension);

    // v1.3.0: CanHandle used to run a native MediaInfo sniff on every file
    // whose extension is not a known media one - including txt/md/json/zip
    // that another plugin is guaranteed to claim anyway. That open ran on the
    // UI thread for every distinct previewed file. Skip the sniff for
    // extensions that are definitely handled elsewhere; genuinely unusual
    // media extensions (e.g. .ts, .rm, .asf) now go through a header check.
    // Deliberately NOT included: ".ts" (TypeScript vs MPEG-TS), ".m3u".
    private static readonly HashSet<string> NonMediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        // text / code / data (TextViewer, MarkdownViewer, CsvViewer)
        ".txt", ".log", ".md", ".markdown", ".mdown", ".json", ".xml", ".csv", ".tsv", ".psv",
        ".ini", ".cfg", ".config", ".yaml", ".yml", ".toml", ".ipynb", ".adoc", ".rst",
        // office (OfficeViewer)
        ".doc", ".docx", ".docm", ".dotx", ".xls", ".xlsx", ".xlsm", ".ppt", ".pptx", ".pptm",
        ".odt", ".ods", ".odp", ".rtf", ".vsd", ".vsdx",
        // archives (ArchiveViewer)
        ".zip", ".rar", ".7z", ".tar", ".gz", ".bz2", ".xz", ".cbz", ".cbr", ".jar", ".apk", ".msi",
        // images (ImageViewer)
        ".png", ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".svg", ".ico",
        ".psd", ".raw", ".heic", ".jxl", ".jxr", ".dcm", ".dicom", ".cur", ".ani", ".icns", ".clip",
        // fonts (FontViewer)
        ".ttf", ".otf", ".woff", ".woff2", ".ttc",
        // pdf / html / app packages / executables
        ".pdf", ".html", ".htm", ".url", ".appx", ".appxbundle", ".msix", ".msixbundle",
        ".deb", ".rpm", ".ipa", ".dmg", ".appimage", ".hap", ".wgt", ".exe", ".dll", ".qlplugin",
        // Playlists are text. MediaInfo can read their targets, but WPFMediaKit
        // cannot render the playlist itself, so claiming one only produced a
        // "Could not render any streams" error card. Let TextViewer show the
        // list instead of opening a media graph that is guaranteed to fail.
        ".m3u", ".m3u8", ".pls", ".xspf", ".asx", ".wax", ".wvx", ".cue",
    };
}
