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
using System;
using System.Windows;

namespace QuickLook.Common.Plugin;

public partial class ContextObject
{
    public static Size DefaultPreviewSize => new(800, 600);

    private Size _preferredSize = DefaultPreviewSize;

    /// <summary>An explicit size supersedes any earlier monitor-dependent request.</summary>
    public Size PreferredSize
    {
        get => _preferredSize;
        set
        {
            ResetLayout();
            _preferredSize = value;
        }
    }

    /// <summary>
    /// v5.0.10: usable area (in DIP) of the monitor the preview window is going
    /// to be shown on. The host sets this before calling <c>IViewer.Prepare</c>
    /// so that <see cref="SetPreferredSizeFit"/> measures against the same
    /// screen the window is placed on afterwards; plugins should not set it
    /// themselves. When it is empty (a plugin used outside the viewer window,
    /// or an old host) the current desktop is used, as before.
    /// </summary>
    public Size HostDesktopSize { get; set; }

    /// <summary>
    /// Set the size of viewer window, scale or shrink to fit (to screen resolution).
    /// The window can take maximum (maxRatio*resolution) space.
    /// </summary>
    /// <param name="size">The desired size.</param>
    /// <param name="maxRatio">The maximum percent (over screen resolution) it can take.</param>
    public double SetPreferredSizeFit(Size size, double maxRatio)
    {
        // v5.0.10 (QL-Win/QuickLook#827): measure against the monitor the host
        // is about to place the window on. Asking the monitor of the foreground
        // window here - while the window itself was centred on another one -
        // was what let a large landscape image be sized for one screen and
        // shown on another, ending up several monitors wide.
        var desktop = LayoutDesktop;

        var ratio = PreviewWindowSizing.FitRatio(size, desktop, maxRatio);

        // v5.2.0: remember what the plugin asked for, so the host can ask the same question
        // again when the window lands on another screen (see RefitToHostDesktop).
        _fitContent = size;
        _fitRatio = maxRatio;
        _fitMode = PreferredSizeFitMode.Contain;

        _preferredSize = new Size { Width = size.Width * ratio, Height = size.Height * ratio };

        return ratio;
    }

    /// <summary>
    /// Sizes an image whose long axis should remain scrollable. The normal fit helper keeps
    /// shrinking both axes until the entire image fits; for a long screenshot or document that
    /// makes the image unreadably narrow.
    /// </summary>
    public void SetPreferredLongImageSizeFit(Size size, double maxRatio)
    {
        var desktop = LayoutDesktop;

        _fitContent = size;
        _fitRatio = maxRatio;
        _fitMode = PreferredSizeFitMode.LongImage;
        _preferredSize = PreviewWindowSizing.FitLongImageWithin(size, desktop, maxRatio);
    }

    private Size LayoutDesktop => HostDesktopSize.Width > 0 && HostDesktopSize.Height > 0
        ? HostDesktopSize : WindowHelper.GetCurrentDesktopSize();

    public void SetPreferredPageSize(Size page, bool showRail)
    {
        _fitContent = page;
        _fitMode = showRail ? PreferredSizeFitMode.PageWithRail : PreferredSizeFitMode.Page;
        _preferredSize = DocumentWindowSizing.FitPageAndRail(page, LayoutDesktop,
            DocumentWindowSizing.DesktopFraction, showRail);
    }

    public void SetPreferredWordSize(Size paper)
    {
        _fitContent = paper;
        _fitMode = PreferredSizeFitMode.Word;
        _preferredSize = DocumentWindowSizing.FitWord(paper, LayoutDesktop);
    }

    private void ResetLayout()
    {
        _fitContent = default;
        _fitRatio = 0;
        _fitMode = PreferredSizeFitMode.None;
    }

    private Size _fitContent;
    private double _fitRatio;
    private PreferredSizeFitMode _fitMode;

    private enum PreferredSizeFitMode
    {
        None,
        Contain,
        LongImage,
        Page,
        PageWithRail,
        Word,
    }

    /// <summary>
    /// v5.2.0: re-runs the last <see cref="SetPreferredSizeFit"/> against the current
    /// <see cref="HostDesktopSize"/> - the "make the content fit" question of the plugin, asked
    /// again for the screen the window is on now. Used when the window is dragged to another
    /// monitor or when the display scaling changes, where the old answer no longer fits.
    /// <para>
    /// Returns false when the plugin did not use the fit helper at all (it set a fixed
    /// <see cref="PreferredSize"/>, e.g. the info panel); the host then only clamps the window.
    /// </para>
    /// </summary>
    public bool RefitToHostDesktop()
    {
        if (_fitContent.Width <= 0d || _fitContent.Height <= 0d ||
            HostDesktopSize.Width <= 0d || HostDesktopSize.Height <= 0d)
            return false;

        var before = PreferredSize;
        switch (_fitMode)
        {
            case PreferredSizeFitMode.Contain:
                SetPreferredSizeFit(_fitContent, _fitRatio);
                break;
            case PreferredSizeFitMode.LongImage:
                SetPreferredLongImageSizeFit(_fitContent, _fitRatio);
                break;
            case PreferredSizeFitMode.Page:
            case PreferredSizeFitMode.PageWithRail:
                SetPreferredPageSize(_fitContent, _fitMode == PreferredSizeFitMode.PageWithRail);
                break;
            case PreferredSizeFitMode.Word:
                SetPreferredWordSize(_fitContent);
                break;
            default:
                return false;
        }

        return PreferredSize != before;
    }

    /// <summary>
    /// v3.31.0: raised when a plugin asks the host to re-apply
    /// <see cref="PreferredSize"/> to the preview window right away (see
    /// <see cref="ApplyPreferredSizeNow"/>). The viewer window subscribes to it;
    /// plugins only call the method, so they no longer have to reach into the
    /// host window through reflection.
    /// </summary>
    public event Action<Size> ResizeRequested;

    /// <summary>
    /// v3.31.0: asks the host to resize and recentre the preview window to the
    /// current <see cref="PreferredSize"/> immediately - used after a plugin has
    /// measured its content (e.g. the first page of a PDF) and the window has to
    /// follow before that content is shown.
    /// <para>
    /// Returns false when no host is listening (for example in plugin unit tests,
    /// or when the context is used outside the viewer window); a plugin should
    /// then simply continue without a resize.
    /// </para>
    /// </summary>
    public bool ApplyPreferredSizeNow()
    {
        var handler = ResizeRequested;
        if (handler == null)
            return false;

        handler(PreferredSize);

        return true;
    }
}
