// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace QuickLook.Plugin.OfficeViewer;

/// <summary>
/// The final fallback when neither the built-in renderer nor a native preview
/// handler can open an Office file. It deliberately does not inherit the app
/// theme, so an Office failure cannot turn into a black-on-black page.
/// </summary>
internal static class OfficeFailureView
{
    internal static Border Create(string path, string detail = null)
    {
        var fileName = Path.GetFileName(path);
        var title = string.IsNullOrWhiteSpace(fileName)
            ? "Unable to preview this document."
            : $"Unable to preview \"{fileName}\".";

        return CreateMessage(
            title,
            detail ?? "The file may be damaged or contain content that neither the built-in renderer nor the native preview can read.");
    }

    internal static Border CreateMessage(string title, string detail)
    {
        var message = new StackPanel
        {
            MaxWidth = 640,
            Margin = new Thickness(24),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        message.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(title)
                ? "Unable to preview this document."
                : title,
            Foreground = new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            FontFamily = new FontFamily("Segoe UI"),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        });
        message.Children.Add(new TextBlock
        {
            Text = string.IsNullOrWhiteSpace(detail)
                ? "The file could not be displayed."
                : detail,
            Margin = new Thickness(0, 9, 0, 0),
            Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66)),
            FontSize = 12.5,
            FontFamily = new FontFamily("Segoe UI"),
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
        });

        return new Border
        {
            Background = Brushes.White,
            Child = message,
        };
    }
}
