// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using TextViewerPlugin = QuickLook.Plugin.TextViewer.Plugin;
using System.IO;

namespace QuickLook.Tests;

internal class TextViewerRoutingTests : SettingsFixture
{
    public void DamagedOfficeFilesAreNeverClaimedAsPlainText()
    {
        var plugin = new TextViewerPlugin();

        foreach (var extension in new[] { ".docx", ".pptx", ".xlsx" })
        {
            var path = Path.Combine(Root, "damaged" + extension);
            File.WriteAllText(path, "This is not an OOXML package.");

            Assert.False(plugin.CanHandle(path),
                $"{extension} remains reserved for the dedicated Office viewer");
        }
    }

    public void OrdinaryTextFilesStillUseTheTextViewer()
    {
        var path = Path.Combine(Root, "notes.txt");
        File.WriteAllText(path, "Ordinary text");

        Assert.True(new TextViewerPlugin().CanHandle(path),
            "the Office routing guard does not affect ordinary text files");
    }
}
