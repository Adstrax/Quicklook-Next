// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using QuickLook.Common.Helpers;
using System;
using System.Windows;

namespace QuickLook.Tests;

internal class PdfWindowSizingTests
{
    private static readonly Size Screen = new(1536d, 960d);
    private static readonly Size A2Page = new(1190d, 1683d);
    private static readonly Size A4Page = new(595d, 842d);

    public void TheFixedRailDoesNotSqueezeAPortraitPage()
    {
        var size = DocumentWindowSizing.FitPageAndRail(A2Page, Screen, 0.9d, showRail: true);
        var pageWidth = size.Width - DocumentWindowSizing.RailWidth;
        var pageHeight = size.Height;

        Assert.True(pageWidth > 0d && pageHeight > 0d, "the page area remains usable");
        Assert.True(Math.Abs(pageWidth / pageHeight - A2Page.Width / A2Page.Height) < 1e-9,
            "the page keeps its aspect ratio");
        Assert.True(Math.Abs(pageHeight - Screen.Height * 0.9d) < 0.01d,
            "a portrait page uses the available height instead of being fitted by its narrowed width");
    }

    public void A4AndA2BothUseTheCompleteReadingArea()
    {
        var a2 = DocumentWindowSizing.FitPageAndRail(A2Page, Screen, 0.9d, showRail: true);
        var a4 = DocumentWindowSizing.FitPageAndRail(A4Page, Screen, 0.9d, showRail: true);

        Assert.True(Math.Abs(a2.Height - a4.Height) < 0.01d,
            "portrait pages of different physical paper sizes share the same fitted height");
        Assert.True(Math.Abs(
            (a2.Width - DocumentWindowSizing.RailWidth) / a2.Height -
            A2Page.Width / A2Page.Height) < 1e-9,
            "the A2 page fills that area with no extra vertical blank band");
    }

    public void ASinglePageDoesNotReserveTheRail()
    {
        var size = DocumentWindowSizing.FitPageAndRail(A2Page, Screen, 0.9d, showRail: false);
        var pageWidth = size.Width;
        var pageHeight = size.Height;

        Assert.True(Math.Abs(pageWidth / pageHeight - A2Page.Width / A2Page.Height) < 1e-9,
            "the page still keeps its aspect ratio");
        Assert.True(pageWidth > size.Width - DocumentWindowSizing.RailWidth,
            "the rail width is no longer subtracted");
    }

    public void UnknownInputsDoNotProduceABrokenWindow()
    {
        Assert.Equal(new Size(), DocumentWindowSizing.FitPageAndRail(
            new Size(0d, 0d), Screen, 0.9d, showRail: true),
            "an empty page has no usable window size");
        Assert.Equal(A2Page, DocumentWindowSizing.FitPageAndRail(
            A2Page, new Size(double.NaN, 0d), 0.9d, showRail: true),
            "an unknown desktop leaves the page size unchanged");
    }
}
