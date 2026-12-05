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
using System.Windows;

namespace QuickLook.Common.Helpers;

/// <summary>
/// v5.6.6: the arithmetic behind the image viewer's wheel zoom.
///
/// <para>
/// Two rules, and both exist because of how the zoom *feels* rather than what it computes:
/// the step is relative (so a notch is the same change at 10% and at 800%), and the two
/// landmarks - fit-to-window and 1:1 - are landed on instead of jumped over. The old
/// implementation snapped onto a landmark from wherever the notch started, so one notch could
/// go from a large image's 0.3 fit straight to 100%, while a picture that already sat near
/// 1:1 barely moved; that is why the same gesture felt different from picture to picture.
/// </para>
/// </summary>
public static class ImageZoom
{
    /// <summary>
    /// Images at or beyond this long-to-short edge ratio open in a scrolling view. Fitting both
    /// axes would otherwise make a long screenshot or document capture only a few pixels wide.
    /// </summary>
    public const double LongImageAspectRatio = 3d;

    /// <summary>One wheel notch changes the factor by this ratio.</summary>
    public const double StepRatio = 1.1d;

    /// <summary>
    /// How much a notch may overshoot a landmark and still land on it. Bigger than 1 so the
    /// landmarks stay reachable with a wheel (a notch that arrives just past 100% still lands on
    /// it), small enough that nothing teleports across them.
    /// </summary>
    public const double LandmarkLandingRatio = 1.3d;

    /// <summary>
    /// The scale that fits <paramref name="content"/> inside <paramref name="viewport"/>.
    /// The viewer's automatic fit and the PDF renderer use this same calculation;
    /// when they used different container dimensions, the first PDF page was
    /// rendered for one size and immediately re-rendered for another.
    /// </summary>
    public static double FitFactor(Size viewport, Size content)
    {
        if (viewport.IsEmpty || content.IsEmpty ||
            viewport.Width <= 0 || viewport.Height <= 0 ||
            content.Width <= 0 || content.Height <= 0)
        {
            return 1d;
        }

        return Math.Min(viewport.Width / content.Width, viewport.Height / content.Height);
    }

    /// <summary>Enlarges small previews proportionally to fit a readable starting area.</summary>
    public static Size EnlargeSmallPreview(Size content)
    {
        var scale = FitFactor(new Size(360, 240), content);
        return scale > 1d ? new Size(content.Width * scale, content.Height * scale) : content;
    }

    /// <summary>
    /// Whether an image is long enough that preserving its complete shape would make it
    /// impractically small. The threshold deliberately leaves ordinary panoramas and document
    /// pages on the existing contain-to-fit path.
    /// </summary>
    public static bool IsLongImage(Size content, double minimumAspectRatio = LongImageAspectRatio)
    {
        if (content.IsEmpty || content.Width <= 0 || content.Height <= 0 ||
            minimumAspectRatio <= 0 || double.IsNaN(minimumAspectRatio) ||
            double.IsInfinity(minimumAspectRatio))
        {
            return false;
        }

        var ratio = Math.Max(content.Width, content.Height) / Math.Min(content.Width, content.Height);
        return ratio >= minimumAspectRatio;
    }

    /// <summary>
    /// The image viewer's fit factor. Ordinary images still contain both axes. A long image
    /// instead fits its short axis, leaving the long axis scrollable at a readable scale.
    /// </summary>
    public static double ImageFitFactor(Size viewport, Size content)
    {
        if (!IsLongImage(content))
            return FitFactor(viewport, content);

        if (viewport.IsEmpty ||
            viewport.Width <= 0 || viewport.Height <= 0 ||
            content.Width <= 0 || content.Height <= 0)
        {
            return 1d;
        }

        return content.Height > content.Width
            ? viewport.Width / content.Width
            : viewport.Height / content.Height;
    }

    /// <summary>
    /// Whether the long axis of a fitted long image actually extends beyond the viewport. A thin
    /// strip can be enlarged into a window that contains all of it; the ordinary mouse wheel should
    /// still zoom in that case instead of being consumed by a scroll that cannot move.
    /// </summary>
    public static bool HasLongAxisOverflow(Size viewport, Size content, double zoomFactor)
    {
        if (!IsLongImage(content) || viewport.IsEmpty || content.IsEmpty ||
            viewport.Width <= 0 || viewport.Height <= 0 ||
            content.Width <= 0 || content.Height <= 0 ||
            zoomFactor <= 0 || double.IsNaN(zoomFactor) || double.IsInfinity(zoomFactor))
        {
            return false;
        }

        // Window chrome, scrollbars and layout rounding can make a fitted strip differ by a
        // fraction of a DIP. Do not let that hairline consume the wheel as a scrubbing gesture.
        const double layoutTolerance = 2d;
        return content.Height > content.Width
            ? content.Height * zoomFactor > viewport.Height + layoutTolerance
            : content.Width * zoomFactor > viewport.Width + layoutTolerance;
    }

    /// <summary>
    /// Keeps zoom inside its normal bounds while always admitting the current fit factor. A very
    /// thin image can need a larger factor than the manual 8x limit merely to fill the short edge
    /// of its window; clamping that fit leaves most of the content area empty and makes the picture
    /// look as though long-image fitting never ran.
    /// </summary>
    public static double LimitZoom(double factor, double minimum, double maximum,
        double fitFactor)
    {
        if (double.IsNaN(factor) || double.IsInfinity(factor))
            return factor;

        var upper = maximum > 0 && !double.IsNaN(maximum) && !double.IsInfinity(maximum)
            ? maximum
            : double.PositiveInfinity;
        if (fitFactor > upper &&
            !double.IsNaN(fitFactor) && !double.IsInfinity(fitFactor))
        {
            upper = fitFactor;
        }

        var lower = minimum > 0 && !double.IsNaN(minimum) && !double.IsInfinity(minimum)
            ? Math.Min(minimum, upper)
            : 0d;
        return Math.Max(lower, Math.Min(factor, upper));
    }

    /// <summary>
    /// The initial decode size for an image preview. A long image must not be decoded into the
    /// short, fully fitted window: that compresses the long axis before the scrolling view gets
    /// its first frame. Keep the short side at its requested device resolution and let the long
    /// side retain the file's aspect ratio; <paramref name="realSize"/> remains the ceiling.
    /// </summary>
    public static Size InitialImageDecodeSize(Size preferredDisplaySize, Size realSize,
        double pixelsPerDipX, double pixelsPerDipY)
    {
        var requested = ToDevicePixels(preferredDisplaySize, pixelsPerDipX, pixelsPerDipY);
        if (!IsLongImage(realSize) || requested.IsEmpty)
            return requested;

        var vertical = realSize.Height > realSize.Width;
        var requestedShortEdge = vertical ? requested.Width : requested.Height;
        var realShortEdge = vertical ? realSize.Width : realSize.Height;
        if (requestedShortEdge <= 0 || realShortEdge <= 0)
            return requested;

        var scale = Math.Min(1d, requestedShortEdge / realShortEdge);
        return new Size(
            Math.Max(1d, Math.Ceiling(realSize.Width * scale)),
            Math.Max(1d, Math.Ceiling(realSize.Height * scale)));
    }

    /// <summary>
    /// The factor <paramref name="notches"/> wheel notches away from <paramref name="current"/>.
    /// Fractional notches are allowed: high-resolution wheels and touchpads send deltas that are
    /// not multiples of 120.
    /// </summary>
    public static double Step(double current, double notches)
    {
        if (current <= 0 || double.IsNaN(current))
            return current;

        return current * Math.Pow(StepRatio, notches);
    }

    /// <summary>
    /// The factor to use when a step from <paramref name="current"/> to <paramref name="requested"/>
    /// crosses <paramref name="landmark"/>. Landing on the landmark is kept, but only when the step
    /// was heading there anyway; a step that would overshoot by more than
    /// <see cref="LandmarkLandingRatio"/> is shortened to that much of the way instead.
    /// </summary>
    public static double LandOnLandmark(double current, double requested, double landmark)
    {
        if (landmark <= 0 || double.IsNaN(landmark) || double.IsNaN(requested))
            return requested;

        var crossing = current < landmark && requested > landmark
                       || current > landmark && requested < landmark;
        if (!crossing)
            return requested;

        var overshoot = requested > landmark ? requested / landmark : landmark / requested;
        if (overshoot <= LandmarkLandingRatio)
            return landmark;

        return requested > landmark
            ? landmark * LandmarkLandingRatio
            : landmark / LandmarkLandingRatio;
    }

    /// <summary>
    /// v6.0.0: converts a WPF display size (DIP) to the device pixels the monitor actually
    /// shows. A first image frame must be decoded in this space: the bitmap is tagged with the
    /// display DPI, so decoding it at the DIP size leaves too few pixels and the fit view has to
    /// magnify them.
    /// </summary>
    public static Size ToDevicePixels(Size displaySize, double pixelsPerDipX, double pixelsPerDipY)
    {
        if (displaySize.IsEmpty ||
            pixelsPerDipX <= 0 || pixelsPerDipY <= 0 ||
            double.IsNaN(pixelsPerDipX) || double.IsNaN(pixelsPerDipY))
        {
            return displaySize;
        }

        return new Size(
            Math.Max(1d, Math.Ceiling(displaySize.Width * pixelsPerDipX)),
            Math.Max(1d, Math.Ceiling(displaySize.Height * pixelsPerDipY)));
    }

    /// <summary>
    /// A re-decode is only worth it when it would add at least this much detail. Smaller gains
    /// would mean decoding the file again for every notch.
    /// </summary>
    public const double DetailGrowthFactor = 1.25d;

    /// <summary>
    /// v5.6.6: how large the file should be decoded for the view as it is now, or an empty size
    /// when what is loaded already covers it.
    ///
    /// <para>
    /// The native provider decodes at the size the window asked for and then scales that
    /// placeholder up to its cap, which is why magnifying a picture used to go soft: the pixels
    /// being magnified were never decoded. Zooming past the loaded detail therefore asks for the
    /// file again at the size actually being looked at - bounded by the file's own size, because
    /// no decode can add detail that is not in the file.
    /// </para>
    /// </summary>
    /// <returns>The size to decode at, or <c>null</c> when the loaded detail already covers it.</returns>
    public static Size? NeededDetailSize(Size viewport, double zoomFactor, double dpiScaleX, double dpiScaleY,
        Size realSize, Size alreadyDecoded)
    {
        if (viewport.IsEmpty || realSize.IsEmpty || zoomFactor <= 0 ||
            double.IsNaN(zoomFactor) || double.IsNaN(dpiScaleX) || double.IsNaN(dpiScaleY) ||
            dpiScaleX <= 0 || dpiScaleY <= 0)
        {
            return null;
        }

        var needed = new Size(
            Math.Min(realSize.Width, viewport.Width * zoomFactor * dpiScaleX),
            Math.Min(realSize.Height, viewport.Height * zoomFactor * dpiScaleY));

        if (needed.Width <= alreadyDecoded.Width * DetailGrowthFactor &&
            needed.Height <= alreadyDecoded.Height * DetailGrowthFactor)
        {
            return null;
        }

        return needed;
    }

    /// <summary>
    /// v6.1.0: how much of the file should be decoded for the current view when the loaded
    /// bitmap keeps its own pixel coordinate space instead of being scaled to the file's
    /// (or the decode cap's) coordinate space.
    /// <para>
    /// The bitmap on screen covers <c>sourceSize * zoomFactor</c> DIPs, so the pixels actually
    /// being magnified are <c>sourceSize * zoomFactor * dpiScale</c>. A larger decode only adds
    /// detail when that exceeds what is already loaded (<see cref="DetailGrowthFactor"/>), and
    /// the file's own size is the ceiling.
    /// </para>
    /// </summary>
    public static Size? NeededDetailSizeForSource(Size sourceSize, double zoomFactor,
        double dpiScaleX, double dpiScaleY, Size realSize)
    {
        if (sourceSize.IsEmpty || realSize.IsEmpty || zoomFactor <= 0 ||
            double.IsNaN(zoomFactor) || double.IsNaN(dpiScaleX) || double.IsNaN(dpiScaleY) ||
            dpiScaleX <= 0 || dpiScaleY <= 0)
        {
            return null;
        }

        var loaded = new Size(sourceSize.Width * dpiScaleX, sourceSize.Height * dpiScaleY);
        var needed = new Size(
            Math.Min(realSize.Width, loaded.Width * zoomFactor),
            Math.Min(realSize.Height, loaded.Height * zoomFactor));

        if (needed.Width <= loaded.Width * DetailGrowthFactor &&
            needed.Height <= loaded.Height * DetailGrowthFactor)
        {
            return null;
        }

        return needed;
    }

    /// <summary>
    /// v6.1.0: the zoom that keeps the same visible size after a bitmap of
    /// <paramref name="oldSourceSize"/> is replaced by one of <paramref name="newSourceSize"/>.
    /// </summary>
    public static double ZoomAfterSourceChange(double currentZoom, Size oldSourceSize, Size newSourceSize)
    {
        if (currentZoom <= 0 || double.IsNaN(currentZoom) ||
            oldSourceSize.IsEmpty || newSourceSize.IsEmpty ||
            oldSourceSize.Width <= 0 || oldSourceSize.Height <= 0 ||
            newSourceSize.Width <= 0 || newSourceSize.Height <= 0)
        {
            return currentZoom;
        }

        return currentZoom * oldSourceSize.Width / newSourceSize.Width;
    }
}
