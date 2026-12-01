// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLook.Plugin.OfficeViewer;
using System;

namespace QuickLook.Tests;

internal class OfficeErrorPageTests
{
    public void DefaultPageHasAnOpaqueBackgroundAndCenteredLayout()
    {
        var html = OfficeErrorPage.Build("Unreadable document", "Parser failed.");

        Assert.True(html.Contains("color-scheme:light", StringComparison.Ordinal),
            "the page asks WebView2 to use light-mode rendering");
        Assert.True(html.Contains("background:#FFFFFF", StringComparison.Ordinal),
            "the default failure page has an opaque white background");
        Assert.True(html.Contains("align-items:center", StringComparison.Ordinal),
            "the failure content is centered vertically");
        Assert.True(html.Contains("justify-content:center", StringComparison.Ordinal),
            "the failure content is centered horizontally");
    }

    public void TitleAndDetailAreHtmlEncoded()
    {
        var html = OfficeErrorPage.Build(
            "<script>alert('title')</script>",
            "\"detail\" & more");

        Assert.True(html.Contains("&lt;script&gt;alert(", StringComparison.Ordinal),
            "the title cannot inject markup");
        Assert.True(html.Contains("&quot;detail&quot; &amp; more", StringComparison.Ordinal),
            "the detail cannot inject markup");
        Assert.False(html.Contains("<script>", StringComparison.Ordinal),
            "the generated page contains no caller-supplied script element");
    }

    public void MissingDetailDoesNotLeaveAnEmptyBlock()
    {
        var html = OfficeErrorPage.Build("Unreadable document");

        Assert.False(html.Contains("class=\"detail\"", StringComparison.Ordinal),
            "an absent explanation does not create a second empty line");
    }

    public void CustomPaperColourIsPreserved()
    {
        var html = OfficeErrorPage.Build(
            "Unreadable presentation",
            background: "#F3F3F3");

        Assert.True(html.Contains("background:#F3F3F3", StringComparison.Ordinal),
            "the presentation page keeps its light desk colour");
    }

    public void MissingTitleUsesTheGenericMessage()
    {
        var html = OfficeErrorPage.Build(null);

        Assert.True(html.Contains("This document cannot be read.", StringComparison.Ordinal),
            "an empty title still gives the reader a useful heading");
    }

    public void FileFailureShowsTheFileNameWithoutTheFullPath()
    {
        var html = OfficeErrorPage.BuildForFile(
            @"C:\private\reports\formats.xlsx",
            "This workbook cannot be read.",
            "The file contains malformed content.");

        Assert.True(html.Contains("This workbook cannot be read: formats.xlsx.", StringComparison.Ordinal),
            "the heading identifies the exact failing file");
        Assert.False(html.Contains(@"C:\private", StringComparison.Ordinal),
            "the heading does not expose the local directory");
    }
}
