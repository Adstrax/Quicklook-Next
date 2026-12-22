// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLook.Plugin.OfficeViewer;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuickLook.Tests;

internal class OfficeFailureViewTests
{
    public void FinalFallbackIsOpaqueAndCenteredRegardlessOfTheme()
    {
        var view = OfficeFailureView.Create(@"C:\papers\damaged.pptx");
        var background = view.Background as SolidColorBrush;
        var message = view.Child as StackPanel;

        Assert.NotNull(background, "the final fallback owns an explicit background");
        Assert.Equal(Colors.White, background.Color,
            "the final fallback does not inherit a dark app theme");
        Assert.NotNull(message, "the final fallback contains a centered message stack");
        Assert.Equal(HorizontalAlignment.Center, message.HorizontalAlignment,
            "the message is centered horizontally");
        Assert.Equal(VerticalAlignment.Center, message.VerticalAlignment,
            "the message is centered vertically");
        Assert.Equal(2, message.Children.Count,
            "the fallback shows a title and one explanation");
    }

    public void FinalFallbackShowsOnlyTheFileName()
    {
        var view = OfficeFailureView.Create(@"C:\private\directory\damaged.pptx");
        var message = (StackPanel)view.Child;
        var title = (TextBlock)message.Children[0];

        Assert.True(title.Text.Contains("damaged.pptx", System.StringComparison.Ordinal),
            "the title identifies the file");
        Assert.False(title.Text.Contains(@"C:\private", System.StringComparison.Ordinal),
            "the title does not expose the full local path");
    }

    public void FinalFallbackCanExplainTheActualFailure()
    {
        var view = OfficeFailureView.Create(
            @"C:\papers\damaged.docx",
            "The file is damaged or incomplete.");
        var message = (StackPanel)view.Child;
        var detail = (TextBlock)message.Children[1];

        Assert.Equal("The file is damaged or incomplete.", detail.Text,
            "the fallback can show the concise failure reason");
        Assert.Equal(Colors.White, ((SolidColorBrush)view.Background).Color,
            "a custom detail keeps the opaque light surface");
    }
}
