// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.IO;
using System.Net;

namespace QuickLook.Plugin.OfficeViewer;

/// <summary>
/// A self-contained Office failure page. An opaque background is required
/// because a transparent WebView2 document can composite to black; the centered
/// layout keeps short failures from looking like content clipped to the corner.
/// </summary>
internal static class OfficeErrorPage
{
    internal static string BuildForFile(
        string path,
        string title,
        string detail = null,
        string background = "#FFFFFF")
    {
        var fileName = Path.GetFileName(path);
        var baseTitle = string.IsNullOrWhiteSpace(title)
            ? "This document cannot be read."
            : title.TrimEnd('.', ' ');
        var fileTitle = string.IsNullOrWhiteSpace(fileName)
            ? baseTitle
            : $"{baseTitle}: {fileName}.";
        return Build(fileTitle, detail, background);
    }

    internal static string Build(
        string title,
        string detail = null,
        string background = "#FFFFFF")
    {
        var safeTitle = WebUtility.HtmlEncode(
            title ?? "This document cannot be read.");
        var safeBackground = string.IsNullOrWhiteSpace(background)
            ? "#FFFFFF"
            : WebUtility.HtmlEncode(background);
        var safeDetail = string.IsNullOrWhiteSpace(detail)
            ? string.Empty
            : $"<div class=\"detail\">{WebUtility.HtmlEncode(detail)}</div>";

        return
            "<!DOCTYPE html><html><head><meta charset=\"utf-8\">" +
            "<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
            "<style>" +
            "html,body{height:100%;margin:0;color-scheme:light}" +
            "body{background:" + safeBackground + ";color:#C42B1C;" +
            "font-family:'Segoe UI',Helvetica,Arial,sans-serif;" +
            "display:flex;align-items:center;justify-content:center;" +
            "box-sizing:border-box;padding:32px}" +
            ".panel{max-width:760px;text-align:center}" +
            ".title{font-size:14px;font-weight:600;line-height:1.55;overflow-wrap:anywhere}" +
            ".detail{margin-top:9px;color:#666;font-size:12.5px;" +
            "line-height:1.55;overflow-wrap:anywhere}" +
            "</style></head><body><main class=\"panel\">" +
            "<div class=\"title\">" + safeTitle + "</div>" +
            safeDetail +
            "</main></body></html>";
    }
}
