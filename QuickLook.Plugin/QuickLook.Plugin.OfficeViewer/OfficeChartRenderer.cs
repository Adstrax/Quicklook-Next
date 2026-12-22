// Copyright © 2017-2026 QL-Win Contributors
//
// This file is part of QuickLookNext program.
//
// This program is free software: you can redistribute it and/or modify
// it under the terms of the GNU General Public License as published by
// the Free Software Foundation, either version 3 of the License, or
// (at your option) any later version.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;
using System.Xml.Linq;

namespace QuickLook.Plugin.OfficeViewer;

/// <summary>
/// Renders the cached chart data in an Office chart part as SVG. Word, Excel and
/// PowerPoint all store chart data with the same DrawingML chart vocabulary, so
/// one renderer keeps their previews consistent and avoids depending on Excel or
/// a local Office installation.
/// </summary>
internal static class OfficeChartRenderer
{
    private static readonly XNamespace A = "http://schemas.openxmlformats.org/drawingml/2006/main";
    private static readonly XNamespace C = "http://schemas.openxmlformats.org/drawingml/2006/chart";

    private static readonly string[] DefaultPalette =
    [
        "#4472C4",
        "#ED7D31",
        "#A5A5A5",
        "#FFC000",
        "#5B9BD5",
        "#70AD47",
        "#264478",
        "#9E480E",
    ];

    internal static string Render(
        XDocument chart,
        IReadOnlyList<string> palette = null,
        Func<XElement, string> resolveColour = null)
    {
        var chartSpace = chart?.Root;
        var root = chartSpace?.Element(C + "chart");
        var plotArea = root?.Element(C + "plotArea");
        if (plotArea is null)
            return string.Empty;

        var colours = palette is { Count: > 0 } ? palette : DefaultPalette;
        var valueAxes = plotArea.Elements(C + "valAx").ToList();
        var groups = new List<ChartGroup>();
        var seriesIndex = 0;
        foreach (var chartNode in plotArea.Elements().Where(IsChartNode))
        {
            var group = ReadChartGroup(
                chartNode,
                colours,
                resolveColour,
                valueAxes,
                ref seriesIndex);
            if (group.Series.Count > 0)
                groups.Add(group);
        }

        if (groups.Count == 0)
            return string.Empty;

        var allSeries = groups.SelectMany(group => group.Series).ToArray();
        var title = root.Element(C + "title")?.Descendants(A + "t")
            .Select(value => value.Value)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
        var legend = root.Element(C + "legend");
        var showLegend = legend is not null && !IsDeleted(legend);
        var legendPosition =
            ((string)legend?.Element(C + "legendPos")?.Attribute("val") ?? "b")
            .ToLowerInvariant();
        if (legendPosition == "tr")
            legendPosition = "t";
        var legendOverlay = Flag(legend, "overlay");
        var categoryCount = Math.Max(
            1,
            allSeries.Max(item => Math.Max(item.Values.Count, item.Categories.Count)));
        var primaryKind = groups.FirstOrDefault(group =>
            group.Kind is not (ChartType.Pie or ChartType.Doughnut or ChartType.Radar))?.Kind ??
            groups[0].Kind;
        var horizontalLegendColumns = Math.Clamp(allSeries.Length, 1, 5);
        var horizontalLegendRows = (int)Math.Ceiling(
            allSeries.Length / (double)horizontalLegendColumns);
        var horizontalLegendHeight = horizontalLegendRows * 24d + 18d;
        var left = primaryKind == ChartType.Horizontal ? 208d : 82d;
        var top = 72d;
        var bottom = 88d;
        var right = groups.Any(group => group.ValueAxisIndex > 0) ? 104d : 30d;
        if (showLegend && !legendOverlay)
        {
            if (legendPosition == "t")
            {
                top += horizontalLegendHeight;
            }
            else if (legendPosition is "l" or "r")
            {
                if (legendPosition == "l")
                    left += 178d;
                else
                    right += 178d;
            }
            else
            {
                bottom += horizontalLegendHeight;
            }
        }
        var plotWidth = 960d - left - right;
        var plotHeight = 540d - top - bottom;
        var numericXyGroup = groups.FirstOrDefault(group =>
            group.Kind is ChartType.Scatter or ChartType.Bubble);
        var categoryAxis = plotArea.Elements()
            .FirstOrDefault(axis => axis.Name.LocalName is "catAx" or "dateAx");
        var categoryNumberFormat = AxisNumberFormat(categoryAxis);
        var valueBounds = new Dictionary<int, AxisBounds>();
        var valueNumberFormats = new Dictionary<int, string>();
        foreach (var axisGroups in groups.GroupBy(group => group.ValueAxisIndex))
        {
            var axisIndex = numericXyGroup is not null && valueAxes.Count > 1
                ? Math.Min(1, valueAxes.Count - 1)
                : axisGroups.Key;
            var axis = axisIndex >= 0 && axisIndex < valueAxes.Count
                ? valueAxes[axisIndex]
                : null;
            valueBounds[axisGroups.Key] = CalculateValueBounds(axisGroups.ToArray(), axis);
            valueNumberFormats[axisGroups.Key] = AxisNumberFormat(axis);
        }
        var primaryBounds = valueBounds.GetValueOrDefault(
            0,
            valueBounds.Values.FirstOrDefault());
        var primaryValueFormat = valueNumberFormats.GetValueOrDefault(0);
        var secondaryValueFormat = valueNumberFormats.GetValueOrDefault(1);
        var xNumberFormat = numericXyGroup is not null && valueAxes.Count > 0
            ? AxisNumberFormat(valueAxes[0])
            : null;
        var xBounds = numericXyGroup is null
            ? new AxisBounds(0d, categoryCount)
            : CalculateXBounds(numericXyGroup.Series);
        var kindName = groups.Count > 1 ? "combo" : primaryKind.ToString().ToLowerInvariant();
        var sb = new StringBuilder(
            $"<svg class=\"chart-svg\" data-chart-kind=\"{kindName}\" " +
            "viewBox=\"0 0 960 540\" role=\"img\" preserveAspectRatio=\"xMidYMid meet\">");
        var background = ResolveColour(
            chartSpace?.Element(C + "spPr")?.Element(A + "solidFill"),
            null,
            resolveColour);
        if (!string.IsNullOrWhiteSpace(background))
        {
            sb.Append($"<rect width=\"960\" height=\"540\" fill=\"{background}\"/>");
        }
        if (!string.IsNullOrWhiteSpace(title))
        {
            sb.Append("<text x=\"480\" y=\"32\" text-anchor=\"middle\" class=\"chart-title\">")
                .Append(WebUtility.HtmlEncode(title))
                .Append("</text>");
        }

        var pieGroups = groups.Where(group =>
            group.Kind is ChartType.Pie or ChartType.Doughnut).ToArray();
        var radarGroups = groups.Where(group => group.Kind == ChartType.Radar).ToArray();
        var cartesianGroups = groups.Where(group =>
            group.Kind is not (ChartType.Pie or ChartType.Doughnut or ChartType.Radar)).ToArray();
        if (cartesianGroups.Length == 0 && pieGroups.Length > 0)
        {
            var pie = pieGroups[0];
            AppendPieChart(
                sb,
                pie.Series[0],
                pie.Kind == ChartType.Doughnut,
                colours,
                pie.FirstSliceAngle,
                pie.HoleSize);
        }
        else if (cartesianGroups.Length == 0 && radarGroups.Length > 0)
        {
            var radar = radarGroups[0];
            AppendRadarChart(
                sb,
                radar,
                categoryCount,
                left,
                top,
                plotWidth,
                plotHeight,
                valueBounds.GetValueOrDefault(radar.ValueAxisIndex, primaryBounds));
        }
        else
        {
            AppendAxes(
                sb,
                plotArea,
                primaryKind,
                left,
                top,
                plotWidth,
                plotHeight,
                primaryBounds,
                xBounds,
                numericXyGroup is not null,
                primaryValueFormat);

            var barGroupCount = cartesianGroups.Count(group =>
                group.Kind is ChartType.Column or ChartType.Horizontal);
            var barGroupIndex = 0;
            foreach (var group in cartesianGroups)
            {
                switch (group.Kind)
                {
                    case ChartType.Horizontal:
                        AppendHorizontalChart(
                            sb,
                            group,
                            barGroupIndex++,
                            Math.Max(1, barGroupCount),
                            categoryCount,
                            left,
                            top,
                            plotWidth,
                            plotHeight,
                            valueBounds.GetValueOrDefault(group.ValueAxisIndex, primaryBounds));
                        break;
                    case ChartType.Line:
                        AppendLineChart(
                            sb,
                            group,
                            categoryCount,
                            left,
                            top,
                            plotWidth,
                            plotHeight,
                            valueBounds.GetValueOrDefault(group.ValueAxisIndex, primaryBounds));
                        break;
                    case ChartType.Area:
                        AppendAreaChart(
                            sb,
                            group,
                            categoryCount,
                            left,
                            top,
                            plotWidth,
                            plotHeight,
                            valueBounds.GetValueOrDefault(group.ValueAxisIndex, primaryBounds));
                        break;
                    case ChartType.Scatter:
                        AppendScatterChart(
                            sb,
                            group,
                            left,
                            top,
                            plotWidth,
                            plotHeight,
                            valueBounds.GetValueOrDefault(group.ValueAxisIndex, primaryBounds),
                            xBounds);
                        break;
                    case ChartType.Bubble:
                        AppendBubbleChart(
                            sb,
                            group,
                            left,
                            top,
                            plotWidth,
                            plotHeight,
                            valueBounds.GetValueOrDefault(group.ValueAxisIndex, primaryBounds),
                            xBounds);
                        break;
                    default:
                        AppendColumnChart(
                            sb,
                            group,
                            barGroupIndex++,
                            Math.Max(1, barGroupCount),
                            categoryCount,
                            left,
                            top,
                            plotWidth,
                            plotHeight,
                            valueBounds.GetValueOrDefault(group.ValueAxisIndex, primaryBounds));
                        break;
                }
            }

            if (valueBounds.TryGetValue(1, out var secondaryBounds))
            {
                AppendSecondaryAxis(
                    sb,
                    valueAxes.Count > 1 ? valueAxes[1] : null,
                    left,
                    top,
                    plotWidth,
                    plotHeight,
                    secondaryBounds,
                    secondaryValueFormat);
            }

            if (numericXyGroup is not null)
            {
                AppendNumericXLabels(
                    sb,
                    left,
                    top,
                    plotWidth,
                    plotHeight,
                    xBounds,
                    xNumberFormat);
            }
            else
            {
                AppendCategoryLabels(
                    sb,
                    allSeries,
                    categoryCount,
                    primaryKind,
                    left,
                    top,
                    plotWidth,
                    plotHeight,
                    categoryNumberFormat);
            }
        }

        if (primaryKind != ChartType.Radar)
        {
            AppendAxisTitles(
                sb,
                plotArea,
                valueAxes,
                primaryKind,
                left,
                top,
                plotWidth,
                plotHeight);
        }
        if (showLegend)
        {
            AppendLegend(
                sb,
                allSeries,
                legendPosition,
                legendOverlay,
                left,
                top,
                plotWidth,
                plotHeight,
                horizontalLegendColumns,
                horizontalLegendRows);
        }
        sb.Append("</svg>");
        return sb.ToString();
    }

    private static bool IsChartNode(XElement element)
        => element.Name.LocalName.EndsWith("Chart", StringComparison.Ordinal);

    private static ChartGroup ReadChartGroup(
        XElement chartNode,
        IReadOnlyList<string> colours,
        Func<XElement, string> resolveColour,
        IReadOnlyList<XElement> valueAxes,
        ref int seriesIndex)
    {
        var kind = DetectChartKind(chartNode);
        var grouping = ReadGrouping(chartNode, kind);
        var axisIds = chartNode.Elements(C + "axId")
            .Select(axis => (string)axis.Attribute("val"))
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var valueAxisIndex = 0;
        if (kind is not (ChartType.Scatter or ChartType.Bubble))
        {
            for (var index = 1; index < valueAxes.Count; index++)
            {
                var axisId = (string)valueAxes[index].Element(C + "axId")?.Attribute("val");
                if (!string.IsNullOrWhiteSpace(axisId) && axisIds.Contains(axisId))
                {
                    valueAxisIndex = index;
                    break;
                }
            }
        }

        var axisNumberFormatIndex = kind is ChartType.Scatter or ChartType.Bubble &&
            valueAxes.Count > 1
            ? 1
            : valueAxisIndex;
        var axisNumberFormat = axisNumberFormatIndex >= 0 &&
            axisNumberFormatIndex < valueAxes.Count
            ? AxisNumberFormat(valueAxes[axisNumberFormatIndex])
            : null;
        var series = new List<ChartSeries>();
        foreach (var item in chartNode.Elements(C + "ser"))
        {
            var values = ChartValues(
                item,
                kind is ChartType.Scatter or ChartType.Bubble ? "yVal" : "val");
            var categories = ChartTextValues(item, "cat");
            var xValues = kind is ChartType.Scatter or ChartType.Bubble
                ? ChartValues(item, "xVal")
                : null;
            var bubbleSizes = kind == ChartType.Bubble
                ? ChartValues(item, "bubbleSize")
                : [];
            if (values.Count == 0)
                continue;

            var name = item.Element(C + "tx")?.Descendants(C + "v")
                .Select(value => value.Value)
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            var fallbackColour = colours[seriesIndex % colours.Count];
            var colour = ResolveSeriesColour(item, fallbackColour, resolveColour);
            var labels = ReadChartLabels(item.Element(C + "dLbls"));
            if (string.IsNullOrWhiteSpace(labels.NumberFormat) &&
                !string.IsNullOrWhiteSpace(axisNumberFormat))
            {
                labels = labels with { NumberFormat = axisNumberFormat };
            }
            var pointLabels = ReadPointLabels(item);
            var pointExplosions = ReadPointExplosions(item);
            var trendlines = ReadTrendlines(item, resolveColour);
            var pointColours = item.Elements(C + "dPt")
                .Select(point => new
                {
                    Index = ParseInteger((string)point.Element(C + "idx")?.Attribute("val"), -1),
                    Colour = ResolveColour(
                        point.Element(C + "spPr")?.Element(A + "solidFill"),
                        null,
                        resolveColour),
                })
                .Where(point => point.Index >= 0)
                .Where(point => !string.IsNullOrWhiteSpace(point.Colour))
                .GroupBy(point => point.Index)
                .ToDictionary(group => group.Key, group => group.Last().Colour);

            series.Add(new ChartSeries(
                string.IsNullOrWhiteSpace(name) ? $"Series {seriesIndex + 1}" : name,
                colour,
                categories,
                values,
                labels,
                pointColours,
                pointLabels,
                xValues,
                bubbleSizes,
                pointExplosions,
                trendlines,
                kind is ChartType.Scatter or ChartType.Bubble
                    ? (string)(item.Element(C + "scatterStyle") ??
                        chartNode.Element(C + "scatterStyle"))?.Attribute("val")
                    : null));
            seriesIndex++;
        }

        var firstSliceAngle = kind is ChartType.Pie or ChartType.Doughnut
            ? Math.Clamp(
                ParseInteger(
                    (string)chartNode.Element(C + "firstSliceAng")?.Attribute("val"),
                    0),
                0,
                360)
            : 0;
        var holeSize = kind == ChartType.Doughnut
            ? Math.Clamp(
                ParseInteger(
                    (string)chartNode.Element(C + "holeSize")?.Attribute("val"),
                    50),
                10,
                90)
            : 0;
        return new ChartGroup(kind, grouping, series, valueAxisIndex, firstSliceAngle, holeSize);
    }

    private static ChartGrouping ReadGrouping(XElement chartNode, ChartType kind)
    {
        if (kind is ChartType.Pie or ChartType.Doughnut or ChartType.Scatter or
            ChartType.Bubble or ChartType.Radar)
            return ChartGrouping.Standard;

        return (string)chartNode.Element(C + "grouping")?.Attribute("val") switch
        {
            "stacked" => ChartGrouping.Stacked,
            "percentStacked" => ChartGrouping.PercentStacked,
            _ => ChartGrouping.Standard,
        };
    }

    private static ChartLabels ReadChartLabels(XElement labels)
    {
        if (labels is null)
            return ChartLabels.Empty;

        return new ChartLabels(
            Flag(labels, "showVal"),
            Flag(labels, "showCatName"),
            Flag(labels, "showSerName"),
            Flag(labels, "showPercent"),
            (string)labels.Element(C + "dLblPos")?.Attribute("val"),
            labels.Element(C + "numFmt")?.Attribute("formatCode")?.Value,
            labels.Element(C + "separator")?.Value);
    }

    private static IReadOnlyDictionary<int, ChartPointLabel> ReadPointLabels(XElement series)
    {
        var labels = new Dictionary<int, ChartPointLabel>();
        foreach (var label in series.Elements(C + "dLbl"))
        {
            var index = ParseInteger(
                (string)label.Element(C + "idx")?.Attribute("val"),
                -1);
            if (index < 0)
                continue;

            var deleted = string.Equals(
                (string)label.Element(C + "delete")?.Attribute("val"),
                "1",
                StringComparison.Ordinal);
            var text = label.Descendants(A + "t")
                .Select(value => value.Value)
                .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));
            var format = label.Element(C + "numFmt")?.Attribute("formatCode")?.Value;
            labels[index] = new ChartPointLabel(deleted, text, format);
        }

        return labels;
    }

    private static IReadOnlyDictionary<int, double> ReadPointExplosions(XElement series)
    {
        var explosions = new Dictionary<int, double>();
        foreach (var point in series.Elements(C + "dPt"))
        {
            var index = ParseInteger((string)point.Element(C + "idx")?.Attribute("val"), -1);
            var explosion = ParseInteger(
                (string)point.Element(C + "explosion")?.Attribute("val"),
                0);
            if (index >= 0 && explosion > 0)
                explosions[index] = Math.Clamp(explosion, 0, 400);
        }

        return explosions;
    }

    private static IReadOnlyList<ChartTrendline> ReadTrendlines(
        XElement series,
        Func<XElement, string> resolveColour)
    {
        var trendlines = new List<ChartTrendline>();
        foreach (var trendline in series.Elements(C + "trendline"))
        {
            var type = (string)trendline.Element(C + "trendlineType")?.Attribute("val");
            if (string.IsNullOrWhiteSpace(type))
                continue;

            trendlines.Add(new ChartTrendline(
                type,
                Math.Clamp(
                    ParseInteger((string)trendline.Element(C + "order")?.Attribute("val"), 2),
                    2,
                    6),
                Math.Max(
                    2,
                    ParseInteger((string)trendline.Element(C + "period")?.Attribute("val"), 5)),
                Math.Clamp(
                    ParseInteger((string)trendline.Element(C + "forward")?.Attribute("val"), 0),
                    0,
                    20),
                Math.Clamp(
                    ParseInteger((string)trendline.Element(C + "backward")?.Attribute("val"), 0),
                    0,
                    20),
                ResolveColour(
                    trendline.Descendants(A + "solidFill").FirstOrDefault(),
                    null,
                    resolveColour)));
        }

        return trendlines;
    }

    private static bool Flag(XElement owner, string name)
    {
        var element = owner?.Element(C + name);
        if (element is null)
            return false;

        var value = (string)element.Attribute("val");
        return string.IsNullOrEmpty(value) ||
               (value != "0" &&
                !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase));
    }

    private static bool IsDeleted(XElement owner)
        => string.Equals(
            (string)owner?.Element(C + "delete")?.Attribute("val"),
            "1",
            StringComparison.Ordinal);

    private static AxisBounds CalculateValueBounds(
        IReadOnlyList<ChartGroup> groups,
        XElement axis)
    {
        if (groups.Any(group => group.Grouping == ChartGrouping.PercentStacked))
            return new AxisBounds(0d, 100d);

        var candidates = new List<double>();
        foreach (var group in groups)
        {
            candidates.AddRange(group.Series.SelectMany(series => series.Values));
            if (group.Grouping == ChartGrouping.Standard)
                continue;

            var categoryCount = Math.Max(
                1,
                group.Series.Max(series => series.Values.Count));
            for (var category = 0; category < categoryCount; category++)
            {
                var positive = 0d;
                var negative = 0d;
                foreach (var series in group.Series)
                {
                    if (category >= series.Values.Count)
                        continue;

                    var value = series.Values[category];
                    if (value >= 0d)
                        positive += value;
                    else
                        negative += value;
                }

                candidates.Add(positive);
                candidates.Add(negative);
            }
        }

        var maximum = Math.Max(0d, candidates.Count == 0 ? 1d : candidates.Max());
        var minimum = Math.Min(0d, candidates.Count == 0 ? 0d : candidates.Min());
        var scaling = axis?.Element(C + "scaling");
        if (double.TryParse(
                (string)scaling?.Element(C + "min")?.Attribute("val"),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var fixedMinimum))
            minimum = fixedMinimum;
        if (double.TryParse(
                (string)scaling?.Element(C + "max")?.Attribute("val"),
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var fixedMaximum))
            maximum = fixedMaximum;
        if (maximum <= minimum || Math.Abs(maximum - minimum) < 0.0001d)
            maximum = minimum + 1d;
        return new AxisBounds(minimum, maximum);
    }

    private static AxisBounds CalculateXBounds(IReadOnlyList<ChartSeries> series)
    {
        var values = series.SelectMany(item => item.XValues ?? [])
            .Where(double.IsFinite)
            .ToArray();
        if (values.Length == 0)
            return new AxisBounds(0d, 1d);

        var minimum = values.Min();
        var maximum = values.Max();
        if (Math.Abs(maximum - minimum) < 0.0001d)
        {
            minimum -= 0.5d;
            maximum += 0.5d;
        }

        return new AxisBounds(minimum, maximum);
    }

    private static void AppendAxes(
        StringBuilder sb,
        XElement plotArea,
        ChartType kind,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        AxisBounds valueBounds,
        AxisBounds xBounds,
        bool scatter,
        string numberFormat)
    {
        var valueAxes = plotArea.Elements(C + "valAx").ToArray();
        var valueAxis = scatter && valueAxes.Length > 1
            ? valueAxes[1]
            : valueAxes.FirstOrDefault();
        var hiddenValueAxis = IsDeleted(valueAxis);
        var showValueGrid = !hiddenValueAxis &&
            valueAxis?.Element(C + "majorGridlines") is { } valueGrid &&
            !IsDeleted(valueGrid);
        var showXGrid = scatter &&
            valueAxes.FirstOrDefault()?.Element(C + "majorGridlines") is { } xGrid &&
            !IsDeleted(xGrid);
        if (kind == ChartType.Horizontal)
        {
            for (var tick = 0; tick <= 4; tick++)
            {
                var ratio = tick / 4d;
                var value = valueBounds.Minimum +
                    (valueBounds.Maximum - valueBounds.Minimum) * ratio;
                var x = left + plotWidth * ratio;
                if (showValueGrid)
                {
                    sb.Append($"<line x1=\"{x:0.#}\" y1=\"{top:0.#}\" " +
                        $"x2=\"{x:0.#}\" y2=\"{top + plotHeight:0.#}\" class=\"chart-grid\"/>");
                }
                if (!hiddenValueAxis)
                {
                    sb.Append($"<text x=\"{x:0.#}\" y=\"{top + plotHeight + 24:0.#}\" " +
                        $"text-anchor=\"middle\" class=\"chart-axis\">" +
                        $"{WebUtility.HtmlEncode(FormatChartNumber(value, numberFormat))}</text>");
                }
            }

            var zeroX = left + plotWidth *
                ((0d - valueBounds.Minimum) / (valueBounds.Maximum - valueBounds.Minimum));
            sb.Append($"<line x1=\"{zeroX:0.#}\" y1=\"{top:0.#}\" " +
                $"x2=\"{zeroX:0.#}\" y2=\"{top + plotHeight:0.#}\" class=\"chart-axis-line\"/>");
            return;
        }

        for (var tick = 0; tick <= 4; tick++)
        {
            var ratio = tick / 4d;
            var value = valueBounds.Minimum +
                (valueBounds.Maximum - valueBounds.Minimum) * ratio;
            var y = top + plotHeight * (1d - ratio);
            if (showValueGrid)
            {
                sb.Append($"<line x1=\"{left:0.#}\" y1=\"{y:0.#}\" " +
                    $"x2=\"{left + plotWidth:0.#}\" y2=\"{y:0.#}\" class=\"chart-grid\"/>");
            }
            if (!hiddenValueAxis)
            {
                sb.Append($"<text x=\"{left - 10:0.#}\" y=\"{y + 4:0.#}\" " +
                    $"text-anchor=\"end\" class=\"chart-axis\">" +
                    $"{WebUtility.HtmlEncode(FormatChartNumber(value, numberFormat))}</text>");
            }
        }

        if (scatter)
        {
            if (showXGrid)
            {
                for (var tick = 0; tick <= 4; tick++)
                {
                    var ratio = tick / 4d;
                    var x = left + plotWidth * ratio;
                    sb.Append($"<line x1=\"{x:0.#}\" y1=\"{top:0.#}\" " +
                        $"x2=\"{x:0.#}\" y2=\"{top + plotHeight:0.#}\" class=\"chart-grid\"/>");
                }
            }
        }

        var zeroRatio = (0d - valueBounds.Minimum) /
            (valueBounds.Maximum - valueBounds.Minimum);
        var zeroY = top + plotHeight * (1d - zeroRatio);
        sb.Append($"<line x1=\"{left:0.#}\" y1=\"{zeroY:0.#}\" " +
            $"x2=\"{left + plotWidth:0.#}\" y2=\"{zeroY:0.#}\" class=\"chart-axis-line\"/>");
        if (scatter)
        {
            var zeroX = left + plotWidth *
                ((0d - xBounds.Minimum) / (xBounds.Maximum - xBounds.Minimum));
            sb.Append($"<line x1=\"{zeroX:0.#}\" y1=\"{top:0.#}\" " +
                $"x2=\"{zeroX:0.#}\" y2=\"{top + plotHeight:0.#}\" class=\"chart-axis-line\"/>");
        }
    }

    private static void AppendSecondaryAxis(
        StringBuilder sb,
        XElement axis,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        AxisBounds bounds,
        string numberFormat)
    {
        if (string.Equals(
                (string)axis?.Element(C + "delete")?.Attribute("val"),
                "1",
                StringComparison.Ordinal))
            return;

        var x = left + plotWidth;
        sb.Append($"<line x1=\"{x:0.#}\" y1=\"{top:0.#}\" x2=\"{x:0.#}\" " +
            $"y2=\"{top + plotHeight:0.#}\" class=\"chart-secondary-axis-line\"/>");
        for (var tick = 0; tick <= 4; tick++)
        {
            var ratio = tick / 4d;
            var value = bounds.Minimum + (bounds.Maximum - bounds.Minimum) * ratio;
            var y = top + plotHeight * (1d - ratio);
            sb.Append($"<text x=\"{x + 8:0.#}\" y=\"{y + 4:0.#}\" " +
                $"text-anchor=\"start\" class=\"chart-secondary-axis chart-axis\">" +
                $"{WebUtility.HtmlEncode(FormatChartNumber(value, numberFormat))}</text>");
        }
    }

    private static void AppendColumnChart(
        StringBuilder sb,
        ChartGroup group,
        int groupIndex,
        int groupCount,
        int categoryCount,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        AxisBounds bounds)
    {
        var categoryWidth = plotWidth / categoryCount;
        var groupWidth = categoryWidth * 0.7d / groupCount;
        var slotLeft = left + categoryWidth * 0.15d + groupIndex * groupWidth;
        var stack = BuildStackLayout(group, categoryCount);
        for (var seriesIndex = 0; seriesIndex < group.Series.Count; seriesIndex++)
        {
            var item = group.Series[seriesIndex];
            var layout = stack[seriesIndex];
            var barWidth = group.Grouping == ChartGrouping.Standard
                ? Math.Max(4d, groupWidth * 0.86d / group.Series.Count)
                : Math.Max(4d, groupWidth * 0.84d);
            for (var valueIndex = 0; valueIndex < layout.Values.Length; valueIndex++)
            {
                var value = layout.Values[valueIndex];
                var baseValue = layout.Bases[valueIndex];
                var endValue = baseValue + value;
                var y1 = ValueToY(baseValue, top, plotHeight, bounds);
                var y2 = ValueToY(endValue, top, plotHeight, bounds);
                var x = group.Grouping == ChartGrouping.Standard
                    ? slotLeft + seriesIndex * barWidth
                    : slotLeft + (groupWidth - barWidth) / 2d;
                sb.Append($"<rect x=\"{x:0.#}\" y=\"{Math.Min(y1, y2):0.#}\" " +
                    $"width=\"{barWidth:0.#}\" height=\"{Math.Abs(y1 - y2):0.#}\" " +
                    $"rx=\"2\" fill=\"{item.Colour}\" data-chart=\"column\"/>");
                if (HasDataLabels(item))
                {
                    var percent = group.Grouping == ChartGrouping.PercentStacked
                        ? Math.Abs(value) / 100d
                        : (double?)null;
                    var label = DataLabelText(item, valueIndex, value, percent);
                    if (label.Length > 0)
                    {
                        var position = item.Labels.Position ?? "outEnd";
                        var labelY = position switch
                        {
                            "inEnd" => value >= 0d
                                ? Math.Min(y1, y2) + 16d
                                : Math.Max(y1, y2) - 8d,
                            "ctr" => (y1 + y2) / 2d + 5d,
                            "inBase" => value >= 0d
                                ? Math.Max(y1, y2) - 8d
                                : Math.Min(y1, y2) + 16d,
                            _ => value >= 0d
                                ? Math.Min(y1, y2) - 6d
                                : Math.Max(y1, y2) + 16d,
                        };
                        var labelClass = position is "inEnd" or "ctr" or "inBase"
                            ? "chart-data chart-data-inverse"
                            : "chart-data";
                        sb.Append($"<text x=\"{x + barWidth / 2d:0.#}\" y=\"{labelY:0.#}\" " +
                            $"text-anchor=\"middle\" class=\"{labelClass}\" " +
                            $"data-label-position=\"{position}\">" +
                            $"{WebUtility.HtmlEncode(Truncate(label, 30))}</text>");
                    }
                }
            }
        }
        AppendCategoryTrendlines(
            sb,
            group,
            categoryCount,
            left,
            top,
            plotWidth,
            plotHeight,
            bounds,
            horizontal: false);
    }

    private static void AppendLineChart(
        StringBuilder sb,
        ChartGroup group,
        int categoryCount,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        AxisBounds bounds)
    {
        var stack = BuildStackLayout(group, categoryCount);
        for (var seriesIndex = 0; seriesIndex < group.Series.Count; seriesIndex++)
        {
            var item = group.Series[seriesIndex];
            var layout = stack[seriesIndex];
            var points = new List<string>();
            for (var index = 0; index < layout.Values.Length; index++)
            {
                var x = left + plotWidth * ((index + 0.5d) / categoryCount);
                var value = layout.Bases[index] + layout.Values[index];
                var y = ValueToY(value, top, plotHeight, bounds);
                points.Add($"{x:0.#},{y:0.#}");
            }

            if (points.Count == 0)
                continue;

            sb.Append($"<polyline points=\"{string.Join(" ", points)}\" fill=\"none\" " +
                $"stroke=\"{item.Colour}\" stroke-width=\"4\" stroke-linejoin=\"round\" " +
                "stroke-linecap=\"round\"/>");
            AppendTrendlineElements(
                sb,
                item.Trendlines,
                Enumerable.Range(1, layout.Values.Length).Select(value => (double)value).ToArray(),
                layout.Values.Select((value, index) => layout.Bases[index] + value).ToArray(),
                x => left + plotWidth * ((x - 0.5d) / categoryCount),
                y => ValueToY(y, top, plotHeight, bounds));
            for (var index = 0; index < points.Count; index++)
            {
                var pair = points[index].Split(',');
                sb.Append($"<circle cx=\"{pair[0]}\" cy=\"{pair[1]}\" r=\"5\" " +
                    $"fill=\"#FFFFFF\" stroke=\"{item.Colour}\" stroke-width=\"3\"/>");
                if (!HasDataLabels(item))
                    continue;

                var value = layout.Bases[index] + layout.Values[index];
                var percent = group.Grouping == ChartGrouping.PercentStacked
                    ? Math.Abs(layout.Values[index]) / 100d
                    : (double?)null;
                var label = DataLabelText(item, index, value, percent);
                if (label.Length == 0)
                    continue;

                var position = item.Labels.Position ?? "t";
                var pointX = ParsePointCoordinate(pair[0]);
                var pointY = ParsePointCoordinate(pair[1]);
                var (labelX, labelY, anchor) = position switch
                {
                    "b" => (pointX, pointY + 20d, "middle"),
                    "l" => (pointX - 8d, pointY + 5d, "end"),
                    "r" => (pointX + 8d, pointY + 5d, "start"),
                    "ctr" => (pointX, pointY + 5d, "middle"),
                    _ => (pointX, pointY - 10d, "middle")
                };
                sb.Append($"<text x=\"{labelX:0.#}\" y=\"{labelY:0.#}\" " +
                    $"text-anchor=\"{anchor}\" class=\"chart-data\" " +
                    $"data-label-position=\"{position}\">" +
                    $"{WebUtility.HtmlEncode(Truncate(label, 30))}</text>");
            }
        }
    }

    private static void AppendAreaChart(
        StringBuilder sb,
        ChartGroup group,
        int categoryCount,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        AxisBounds bounds)
    {
        var stack = BuildStackLayout(group, categoryCount);
        for (var seriesIndex = 0; seriesIndex < group.Series.Count; seriesIndex++)
        {
            var item = group.Series[seriesIndex];
            var layout = stack[seriesIndex];
            if (layout.Values.Length == 0)
                continue;

            var topPoints = new List<string>();
            var basePoints = new List<string>();
            for (var index = 0; index < layout.Values.Length; index++)
            {
                var x = left + plotWidth * ((index + 0.5d) / categoryCount);
                var endY = ValueToY(
                    layout.Bases[index] + layout.Values[index],
                    top,
                    plotHeight,
                    bounds);
                var baseY = ValueToY(layout.Bases[index], top, plotHeight, bounds);
                topPoints.Add($"{x:0.#} {endY:0.#}");
                basePoints.Insert(0, $"{x:0.#} {baseY:0.#}");
            }

            sb.Append($"<path d=\"M {topPoints[0]} L {string.Join(" L ", topPoints.Skip(1))} " +
                $"L {string.Join(" L ", basePoints)} Z\" fill=\"{item.Colour}\" " +
                $"fill-opacity=\"0.34\" stroke=\"{item.Colour}\" stroke-width=\"3\" " +
                "stroke-linejoin=\"round\"/>");
            if (!HasDataLabels(item))
                continue;

            for (var index = 0; index < topPoints.Count; index++)
            {
                var coordinates = topPoints[index].Split(' ');
                var value = layout.Bases[index] + layout.Values[index];
                var percent = group.Grouping == ChartGrouping.PercentStacked
                    ? Math.Abs(layout.Values[index]) / 100d
                    : (double?)null;
                var label = DataLabelText(item, index, value, percent);
                if (label.Length == 0)
                    continue;

                var position = item.Labels.Position ?? "ctr";
                var pointX = ParsePointCoordinate(coordinates[0]);
                var pointY = ParsePointCoordinate(coordinates[1]);
                var labelY = position == "b" ? pointY + 20d : pointY - 8d;
                sb.Append($"<text x=\"{pointX:0.#}\" y=\"{labelY:0.#}\" " +
                    $"text-anchor=\"middle\" class=\"chart-data\" " +
                    $"data-label-position=\"{position}\">" +
                    $"{WebUtility.HtmlEncode(Truncate(label, 30))}</text>");
            }
        }
    }

    private static void AppendHorizontalChart(
        StringBuilder sb,
        ChartGroup group,
        int groupIndex,
        int groupCount,
        int categoryCount,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        AxisBounds bounds)
    {
        var categoryHeight = plotHeight / categoryCount;
        var groupHeight = categoryHeight * 0.64d / groupCount;
        var slotTop = top + categoryHeight * 0.18d + groupIndex * groupHeight;
        var stack = BuildStackLayout(group, categoryCount);
        for (var seriesIndex = 0; seriesIndex < group.Series.Count; seriesIndex++)
        {
            var item = group.Series[seriesIndex];
            var layout = stack[seriesIndex];
            var barHeight = group.Grouping == ChartGrouping.Standard
                ? Math.Max(3d, groupHeight * 0.84d / group.Series.Count)
                : Math.Max(3d, groupHeight * 0.84d);
            for (var valueIndex = 0;
                valueIndex < Math.Min(categoryCount, layout.Values.Length);
                valueIndex++)
            {
                var value = layout.Values[valueIndex];
                var baseValue = layout.Bases[valueIndex];
                var endValue = baseValue + value;
                var x1 = ValueToAxisX(baseValue, left, plotWidth, bounds);
                var x2 = ValueToAxisX(endValue, left, plotWidth, bounds);
                var y = group.Grouping == ChartGrouping.Standard
                    ? slotTop + seriesIndex * barHeight
                    : slotTop + (groupHeight - barHeight) / 2d;
                sb.Append($"<rect x=\"{Math.Min(x1, x2):0.#}\" y=\"{y:0.#}\" " +
                    $"width=\"{Math.Abs(x2 - x1):0.#}\" height=\"{barHeight:0.#}\" " +
                    $"rx=\"2\" fill=\"{item.Colour}\" data-chart=\"horizontal\"/>");
                if (HasDataLabels(item))
                {
                    var percent = group.Grouping == ChartGrouping.PercentStacked
                        ? Math.Abs(value) / 100d
                        : (double?)null;
                    var label = DataLabelText(item, valueIndex, value, percent);
                    if (label.Length > 0)
                    {
                        var position = item.Labels.Position ?? "outEnd";
                        var centerY = y + barHeight / 2d + 5d;
                        var labelX = position switch
                        {
                            "inEnd" => value >= 0d ? Math.Max(x1, x2) - 6d : Math.Min(x1, x2) + 6d,
                            "ctr" => (x1 + x2) / 2d,
                            "inBase" => value >= 0d ? Math.Min(x1, x2) + 6d : Math.Max(x1, x2) - 6d,
                            _ => value >= 0d ? Math.Max(x1, x2) + 6d : Math.Min(x1, x2) - 6d,
                        };
                        var anchor = position switch
                        {
                            "inEnd" => value >= 0d ? "end" : "start",
                            "inBase" => value >= 0d ? "start" : "end",
                            "ctr" => "middle",
                            _ => value >= 0d ? "start" : "end",
                        };
                        var labelClass = position is "inEnd" or "ctr" or "inBase"
                            ? "chart-data chart-data-inverse"
                            : "chart-data";
                        sb.Append($"<text x=\"{labelX:0.#}\" y=\"{centerY:0.#}\" " +
                            $"text-anchor=\"{anchor}\" class=\"{labelClass}\" " +
                            $"data-label-position=\"{position}\">" +
                            $"{WebUtility.HtmlEncode(Truncate(label, 30))}</text>");
                    }
                }
            }
        }
        AppendCategoryTrendlines(
            sb,
            group,
            categoryCount,
            left,
            top,
            plotWidth,
            plotHeight,
            bounds,
            horizontal: true);
    }

    private static void AppendScatterChart(
        StringBuilder sb,
        ChartGroup group,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        AxisBounds yBounds,
        AxisBounds xBounds)
    {
        foreach (var item in group.Series)
        {
            var points = new List<(int Index, double X, double Y)>();
            for (var index = 0;
                index < item.Values.Count && index < (item.XValues?.Count ?? 0);
                index++)
            {
                var xValue = item.XValues[index];
                var yValue = item.Values[index];
                if (!double.IsFinite(xValue) || !double.IsFinite(yValue))
                    continue;

                var x = left + plotWidth *
                    ((xValue - xBounds.Minimum) / (xBounds.Maximum - xBounds.Minimum));
                var y = ValueToY(yValue, top, plotHeight, yBounds);
                points.Add((index, x, y));
            }

            var style = item.ScatterStyle ?? "lineMarker";
            if (style is "line" or "lineMarker" or "smooth" or "smoothMarker")
            {
                var joined = string.Join(" ", points.Select(point =>
                    $"{point.X:0.#},{point.Y:0.#}"));
                if (joined.Length > 0)
                {
                    sb.Append($"<polyline points=\"{joined}\" fill=\"none\" " +
                        $"stroke=\"{item.Colour}\" stroke-width=\"4\" " +
                        "stroke-linejoin=\"round\" stroke-linecap=\"round\"/>");
                }
            }
            AppendTrendlineElements(
                sb,
                item.Trendlines,
                item.XValues,
                item.Values,
                x => left + plotWidth *
                    ((x - xBounds.Minimum) / (xBounds.Maximum - xBounds.Minimum)),
                y => ValueToY(y, top, plotHeight, yBounds));

            foreach (var point in points)
            {
                sb.Append($"<circle cx=\"{point.X:0.#}\" cy=\"{point.Y:0.#}\" r=\"6\" " +
                    $"fill=\"{item.Colour}\" stroke=\"#FFFFFF\" stroke-width=\"2\" " +
                    "data-chart=\"scatter-point\"/>");
                if (!HasDataLabels(item))
                    continue;

                var label = DataLabelText(item, point.Index, item.Values[point.Index]);
                if (label.Length == 0)
                    continue;

                var position = item.Labels.Position ?? "r";
                var (labelX, labelY, anchor) = position switch
                {
                    "l" => (point.X - 9d, point.Y + 5d, "end"),
                    "t" => (point.X, point.Y - 10d, "middle"),
                    "b" => (point.X, point.Y + 20d, "middle"),
                    "ctr" => (point.X, point.Y + 5d, "middle"),
                    _ => (point.X + 9d, point.Y + 5d, "start")
                };
                sb.Append($"<text x=\"{labelX:0.#}\" y=\"{labelY:0.#}\" " +
                    $"text-anchor=\"{anchor}\" class=\"chart-data\" " +
                    $"data-label-position=\"{position}\">" +
                    $"{WebUtility.HtmlEncode(Truncate(label, 30))}</text>");
            }
        }
    }

    private static void AppendBubbleChart(
        StringBuilder sb,
        ChartGroup group,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        AxisBounds yBounds,
        AxisBounds xBounds)
    {
        var largest = group.Series.SelectMany(series => series.BubbleSizes)
            .Where(double.IsFinite)
            .DefaultIfEmpty(0d)
            .Max();
        foreach (var series in group.Series)
        {
            var points = new List<(int Index, double X, double Y)>();
            for (var index = 0;
                index < series.Values.Count &&
                index < (series.XValues?.Count ?? 0);
                index++)
            {
                var xValue = series.XValues[index];
                var yValue = series.Values[index];
                if (!double.IsFinite(xValue) || !double.IsFinite(yValue))
                    continue;

                var rawSize = index < series.BubbleSizes.Count
                    ? Math.Max(0d, series.BubbleSizes[index])
                    : largest > 0d ? largest / 4d : 1d;
                var radius = largest > 0d
                    ? 5d + 22d * Math.Sqrt(rawSize / largest)
                    : 10d;
                var x = left + plotWidth *
                    ((xValue - xBounds.Minimum) / (xBounds.Maximum - xBounds.Minimum));
                var y = ValueToY(yValue, top, plotHeight, yBounds);
                points.Add((index, x, y));
                sb.Append($"<circle cx=\"{x:0.#}\" cy=\"{y:0.#}\" r=\"{radius:0.#}\" " +
                    $"fill=\"{series.Colour}\" fill-opacity=\"0.58\" " +
                    "stroke=\"#FFFFFF\" stroke-width=\"2\" data-chart=\"bubble\" " +
                    $"data-bubble-size=\"{rawSize.ToString("0.###", CultureInfo.InvariantCulture)}\"/>");
                if (!HasDataLabels(series))
                    continue;

                var label = DataLabelText(series, index, yValue);
                if (label.Length == 0)
                    continue;
                sb.Append($"<text x=\"{x + radius + 5d:0.#}\" y=\"{y + 5d:0.#}\" " +
                    "text-anchor=\"start\" class=\"chart-data\">" +
                    $"{WebUtility.HtmlEncode(Truncate(label, 30))}</text>");
            }

            if (points.Count > 0)
            {
                AppendTrendlineElements(
                    sb,
                    series.Trendlines,
                    series.XValues,
                    series.Values,
                    x => left + plotWidth *
                        ((x - xBounds.Minimum) / (xBounds.Maximum - xBounds.Minimum)),
                    y => ValueToY(y, top, plotHeight, yBounds));
            }
        }
    }

    private static void AppendRadarChart(
        StringBuilder sb,
        ChartGroup group,
        int categoryCount,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        AxisBounds bounds)
    {
        var centreX = left + plotWidth / 2d;
        var centreY = top + plotHeight / 2d;
        var radius = Math.Max(20d, Math.Min(plotWidth, plotHeight) * 0.41d);
        for (var ring = 1; ring <= 4; ring++)
        {
            var ringPoints = Enumerable.Range(0, categoryCount)
                .Select(index => PolarPoint(
                    centreX,
                    centreY,
                    radius * ring / 4d,
                    -90d + index * 360d / categoryCount))
                .Select(point => $"{point.X:0.#},{point.Y:0.#}");
            sb.Append($"<polygon points=\"{string.Join(" ", ringPoints)}\" " +
                "fill=\"none\" class=\"chart-radar-grid\"/>");
        }

        for (var category = 0; category < categoryCount; category++)
        {
            var angle = -90d + category * 360d / categoryCount;
            var end = PolarPoint(centreX, centreY, radius, angle);
            sb.Append($"<line x1=\"{centreX:0.#}\" y1=\"{centreY:0.#}\" " +
                $"x2=\"{end.X:0.#}\" y2=\"{end.Y:0.#}\" class=\"chart-radar-axis\"/>");
            var labelPoint = PolarPoint(centreX, centreY, radius + 22d, angle);
            var label = category < group.Series[0].Categories.Count
                ? group.Series[0].Categories[category]
                : (category + 1).ToString(CultureInfo.InvariantCulture);
            var anchor = Math.Cos(angle * Math.PI / 180d) switch
            {
                > 0.2d => "start",
                < -0.2d => "end",
                _ => "middle",
            };
            sb.Append($"<text x=\"{labelPoint.X:0.#}\" y=\"{labelPoint.Y + 4d:0.#}\" " +
                $"text-anchor=\"{anchor}\" class=\"chart-axis\">" +
                $"{WebUtility.HtmlEncode(Truncate(label, 14))}</text>");
        }

        var range = Math.Max(0.0001d, bounds.Maximum - bounds.Minimum);
        foreach (var series in group.Series)
        {
            var points = new List<string>();
            for (var category = 0;
                category < categoryCount && category < series.Values.Count;
                category++)
            {
                var ratio = Math.Clamp(
                    (series.Values[category] - bounds.Minimum) / range,
                    0d,
                    1d);
                var point = PolarPoint(
                    centreX,
                    centreY,
                    radius * ratio,
                    -90d + category * 360d / categoryCount);
                points.Add($"{point.X:0.#},{point.Y:0.#}");
            }
            if (points.Count == 0)
                continue;

            sb.Append($"<polygon points=\"{string.Join(" ", points)}\" " +
                $"fill=\"{series.Colour}\" fill-opacity=\"0.18\" " +
                $"stroke=\"{series.Colour}\" stroke-width=\"3\" " +
                "stroke-linejoin=\"round\" data-chart=\"radar\"/>");
        }
    }

    private static void AppendCategoryTrendlines(
        StringBuilder sb,
        ChartGroup group,
        int categoryCount,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        AxisBounds bounds,
        bool horizontal)
    {
        if (group.Grouping != ChartGrouping.Standard)
            return;

        foreach (var series in group.Series)
        {
            if (series.Trendlines.Count == 0 || series.Values.Count < 2)
                continue;

            var xValues = Enumerable.Range(1, series.Values.Count)
                .Select(index => (double)index)
                .ToArray();
            Func<double, double> categoryCoordinate = value =>
                horizontal
                    ? top + plotHeight * ((value - 0.5d) / categoryCount)
                    : left + plotWidth * ((value - 0.5d) / categoryCount);
            Func<double, double> valueCoordinate = value =>
                horizontal
                    ? ValueToAxisX(value, left, plotWidth, bounds)
                    : ValueToY(value, top, plotHeight, bounds);
            AppendTrendlineElements(
                sb,
                series.Trendlines,
                xValues,
                series.Values,
                categoryCoordinate,
                valueCoordinate,
                swapAxes: horizontal);
        }
    }

    private static void AppendTrendlineElements(
        StringBuilder sb,
        IReadOnlyList<ChartTrendline> trendlines,
        IReadOnlyList<double> xValues,
        IReadOnlyList<double> yValues,
        Func<double, double> xMap,
        Func<double, double> yMap,
        bool swapAxes = false)
    {
        if (trendlines.Count == 0 || xValues is null || yValues is null)
            return;

        foreach (var trendline in trendlines)
        {
            var points = TrendlinePoints(xValues, yValues, trendline);
            if (points.Count < 2)
                continue;

            var coordinates = points.Select(point =>
            {
                var first = xMap(point.X);
                var second = yMap(point.Y);
                return swapAxes
                    ? $"{second:0.#},{first:0.#}"
                    : $"{first:0.#},{second:0.#}";
            });
            var colour = string.IsNullOrWhiteSpace(trendline.Colour)
                ? "#6B6B6B"
                : trendline.Colour;
            sb.Append($"<polyline points=\"{string.Join(" ", coordinates)}\" fill=\"none\" " +
                $"stroke=\"{colour}\" stroke-width=\"2.5\" stroke-dasharray=\"7 5\" " +
                "stroke-linecap=\"round\" stroke-linejoin=\"round\" class=\"chart-trendline\" " +
                $"data-trendline=\"{WebUtility.HtmlEncode(trendline.Type)}\"/>");
        }
    }

    private static IReadOnlyList<(double X, double Y)> TrendlinePoints(
        IReadOnlyList<double> xValues,
        IReadOnlyList<double> yValues,
        ChartTrendline trendline)
    {
        var pairs = Enumerable.Range(0, Math.Min(xValues.Count, yValues.Count))
            .Select(index => (X: xValues[index], Y: yValues[index]))
            .Where(point => double.IsFinite(point.X) && double.IsFinite(point.Y))
            .ToArray();
        if (pairs.Length < 2)
            return [];

        if (string.Equals(trendline.Type, "movingAvg", StringComparison.OrdinalIgnoreCase))
        {
            var period = Math.Clamp(trendline.Period, 2, Math.Max(2, pairs.Length));
            var moving = new List<(double X, double Y)>();
            for (var index = period - 1; index < pairs.Length; index++)
            {
                moving.Add((
                    pairs[index].X,
                    Enumerable.Range(index - period + 1, period)
                        .Average(position => pairs[position].Y)));
            }

            return moving;
        }

        if (!TryFitTrendline(pairs, trendline, out var predict))
            return [];

        var minimum = pairs.Min(point => point.X) - trendline.Backward;
        var maximum = pairs.Max(point => point.X) + trendline.Forward;
        if (maximum <= minimum)
            maximum = minimum + 1d;

        var result = new List<(double X, double Y)>(50);
        for (var index = 0; index < 50; index++)
        {
            var x = minimum + (maximum - minimum) * index / 49d;
            var y = predict(x);
            if (double.IsFinite(y))
                result.Add((x, y));
        }

        return result;
    }

    private static bool TryFitTrendline(
        IReadOnlyList<(double X, double Y)> points,
        ChartTrendline trendline,
        out Func<double, double> predict)
    {
        predict = null;
        switch (trendline.Type.ToLowerInvariant())
        {
            case "linear":
                if (!TryFitLinear(
                        points.Select(point => point.X).ToArray(),
                        points.Select(point => point.Y).ToArray(),
                        out var linearSlope,
                        out var linearIntercept,
                        out _))
                    return false;

                predict = x => linearIntercept + linearSlope * x;
                return true;
            case "exp":
                if (points.Any(point => point.Y <= 0d) ||
                    !TryFitLinear(
                        points.Select(point => point.X).ToArray(),
                        points.Select(point => Math.Log(point.Y)).ToArray(),
                        out var exponentialSlope,
                        out var exponentialIntercept,
                        out _))
                    return false;

                predict = x => Math.Exp(exponentialIntercept + exponentialSlope * x);
                return true;
            case "log":
                var logPoints = points.Where(point => point.X > 0d).ToArray();
                if (logPoints.Length < 2 ||
                    !TryFitLinear(
                        logPoints.Select(point => Math.Log(point.X)).ToArray(),
                        logPoints.Select(point => point.Y).ToArray(),
                        out var logSlope,
                        out var logIntercept,
                        out _))
                    return false;

                predict = x => x > 0d ? logIntercept + logSlope * Math.Log(x) : double.NaN;
                return true;
            case "power":
                var powerPoints = points.Where(point => point.X > 0d && point.Y > 0d).ToArray();
                if (powerPoints.Length < 2 ||
                    !TryFitLinear(
                        powerPoints.Select(point => Math.Log(point.X)).ToArray(),
                        powerPoints.Select(point => Math.Log(point.Y)).ToArray(),
                        out var powerExponent,
                        out var powerIntercept,
                        out _))
                    return false;

                var coefficient = Math.Exp(powerIntercept);
                predict = x => x > 0d
                    ? coefficient * Math.Pow(x, powerExponent)
                    : double.NaN;
                return true;
            case "poly":
                return TryFitPolynomial(points, trendline.Order, out predict);
            default:
                return false;
        }
    }

    private static bool TryFitLinear(
        IReadOnlyList<double> xValues,
        IReadOnlyList<double> yValues,
        out double slope,
        out double intercept,
        out Func<double, double> predict)
    {
        slope = 0d;
        intercept = 0d;
        predict = null;
        var count = Math.Min(xValues.Count, yValues.Count);
        if (count < 2)
            return false;

        var averageX = xValues.Take(count).Average();
        var averageY = yValues.Take(count).Average();
        var denominator = 0d;
        var numerator = 0d;
        for (var index = 0; index < count; index++)
        {
            var dx = xValues[index] - averageX;
            denominator += dx * dx;
            numerator += dx * (yValues[index] - averageY);
        }

        if (Math.Abs(denominator) < 0.0000001d)
            return false;

        slope = numerator / denominator;
        intercept = averageY - slope * averageX;
        var fittedIntercept = intercept;
        var fittedSlope = slope;
        predict = x => fittedIntercept + fittedSlope * x;
        return true;
    }

    private static bool TryFitPolynomial(
        IReadOnlyList<(double X, double Y)> points,
        int order,
        out Func<double, double> predict)
    {
        predict = null;
        order = Math.Clamp(order, 2, Math.Min(5, points.Count - 1));
        if (order < 2)
            return false;

        var size = order + 1;
        var matrix = new double[size, size + 1];
        for (var row = 0; row < size; row++)
        {
            for (var column = 0; column < size; column++)
            {
                matrix[row, column] = points.Sum(point =>
                    Math.Pow(point.X, row + column));
            }
            matrix[row, size] = points.Sum(point =>
                point.Y * Math.Pow(point.X, row));
        }

        for (var pivot = 0; pivot < size; pivot++)
        {
            var best = pivot;
            for (var row = pivot + 1; row < size; row++)
            {
                if (Math.Abs(matrix[row, pivot]) > Math.Abs(matrix[best, pivot]))
                    best = row;
            }

            if (Math.Abs(matrix[best, pivot]) < 0.0000001d)
                return false;
            if (best != pivot)
            {
                for (var column = pivot; column <= size; column++)
                    (matrix[pivot, column], matrix[best, column]) =
                        (matrix[best, column], matrix[pivot, column]);
            }

            var divisor = matrix[pivot, pivot];
            for (var column = pivot; column <= size; column++)
                matrix[pivot, column] /= divisor;

            for (var row = 0; row < size; row++)
            {
                if (row == pivot)
                    continue;

                var factor = matrix[row, pivot];
                for (var column = pivot; column <= size; column++)
                    matrix[row, column] -= factor * matrix[pivot, column];
            }
        }

        var coefficients = Enumerable.Range(0, size)
            .Select(index => matrix[index, size])
            .ToArray();
        predict = x =>
        {
            var value = 0d;
            for (var index = coefficients.Length - 1; index >= 0; index--)
                value = value * x + coefficients[index];
            return value;
        };
        return true;
    }

    private static StackLayout[] BuildStackLayout(ChartGroup group, int categoryCount)
    {
        var layouts = new StackLayout[group.Series.Count];
        for (var index = 0; index < layouts.Length; index++)
        {
            var values = group.Series[index].Values.ToArray();
            if (group.Grouping == ChartGrouping.PercentStacked)
            {
                for (var category = 0; category < values.Length; category++)
                {
                    var total = group.Series
                        .Where(series => category < series.Values.Count)
                        .Sum(series => Math.Abs(series.Values[category]));
                    if (total > 0.0001d)
                        values[category] = values[category] / total * 100d;
                }
            }

            var length = Math.Max(categoryCount, values.Length);
            layouts[index] = new StackLayout(
                Enumerable.Repeat(0d, length).ToArray(),
                Enumerable.Repeat(0d, length).ToArray());
            for (var category = 0; category < values.Length; category++)
                layouts[index].Values[category] = values[category];
        }

        if (group.Grouping == ChartGrouping.Standard)
            return layouts;

        for (var seriesIndex = 0; seriesIndex < layouts.Length; seriesIndex++)
        {
            for (var category = 0; category < categoryCount; category++)
            {
                var positive = 0d;
                var negative = 0d;
                for (var prior = 0; prior < seriesIndex; prior++)
                {
                    var priorValue = layouts[prior].Values[category];
                    if (priorValue >= 0d)
                        positive += priorValue;
                    else
                        negative += priorValue;
                }

                var current = layouts[seriesIndex].Values[category];
                layouts[seriesIndex].Bases[category] =
                    current >= 0d ? positive : negative;
            }
        }

        return layouts;
    }

    private static void AppendPieChart(
        StringBuilder sb,
        ChartSeries series,
        bool doughnut,
        IReadOnlyList<string> palette,
        int firstSliceAngle,
        int holeSize)
    {
        var total = series.Values.Sum(Math.Abs);
        if (total <= 0.0001d)
            return;

        const double centreX = 480d;
        const double centreY = 286d;
        const double radius = 174d;
        var angle = -90d + firstSliceAngle;
        for (var index = 0; index < series.Values.Count; index++)
        {
            var sweep = Math.Abs(series.Values[index]) / total * 360d;
            if (sweep <= 0d)
                continue;

            var colour = series.PointColours.GetValueOrDefault(
                index,
                palette[index % palette.Count]);
            var end = angle + sweep;
            var middle = angle + sweep / 2d;
            var explosion = series.PointExplosions.GetValueOrDefault(index, 0d);
            var explosionPoint = PolarPoint(
                centreX,
                centreY,
                radius * Math.Clamp(explosion, 0d, 400d) / 100d,
                middle);
            var sliceCentreX = explosionPoint.X;
            var sliceCentreY = explosionPoint.Y;
            if (series.Values.Count == 1)
            {
                sb.Append($"<circle cx=\"{sliceCentreX:0.###}\" cy=\"{sliceCentreY:0.###}\" " +
                    $"r=\"{radius}\" " +
                    $"fill=\"{colour}\" data-chart=\"slice\" " +
                    $"data-explosion=\"{explosion.ToString("0.###", CultureInfo.InvariantCulture)}\"/>");
            }
            else
            {
                var startPoint = PolarPoint(sliceCentreX, sliceCentreY, radius, angle);
                var endPoint = PolarPoint(sliceCentreX, sliceCentreY, radius, end);
                var largeArc = sweep > 180d ? 1 : 0;
                sb.Append($"<path d=\"M {sliceCentreX:0.#} {sliceCentreY:0.#} " +
                    $"L {startPoint.X:0.###} {startPoint.Y:0.###} " +
                    $"A {radius:0.#} {radius:0.#} 0 {largeArc} 1 " +
                    $"{endPoint.X:0.###} {endPoint.Y:0.###} Z\" " +
                    $"fill=\"{colour}\" data-chart=\"slice\" " +
                    $"data-explosion=\"{explosion.ToString("0.###", CultureInfo.InvariantCulture)}\"/>");
            }

            if (sweep >= 18d && HasDataLabels(series))
            {
                var value = series.Values[index];
                var label = DataLabelText(series, index, value, Math.Abs(value) / total);
                if (label.Length == 0)
                {
                    angle = end;
                    continue;
                }

                var position = series.Labels.Position ?? "bestFit";
                var radiusRatio = position switch
                {
                    "inEnd" => 0.78d,
                    "ctr" => 0.58d,
                    "outEnd" => 1.04d,
                    _ => 0.66d,
                };
                var labelPoint = PolarPoint(
                    sliceCentreX,
                    sliceCentreY,
                    radius * radiusRatio,
                    middle);
                var labelClass = position == "outEnd"
                    ? "chart-pie-label chart-pie-label-outside"
                    : "chart-pie-label";
                sb.Append($"<text x=\"{labelPoint.X:0.#}\" y=\"{labelPoint.Y:0.#}\" " +
                    $"text-anchor=\"middle\" class=\"{labelClass}\" " +
                    $"data-label-position=\"{position}\">")
                    .Append(WebUtility.HtmlEncode(Truncate(label, 22)))
                    .Append("</text>");
            }

            angle = end;
        }

        if (doughnut)
        {
            sb.Append($"<circle cx=\"{centreX}\" cy=\"{centreY}\" " +
                $"r=\"{radius * (holeSize / 100d):0.#}\" " +
                $"fill=\"#FFFFFF\" data-hole-size=\"{holeSize}\"/>");
        }
    }

    private static void AppendCategoryLabels(
        StringBuilder sb,
        IReadOnlyList<ChartSeries> series,
        int categoryCount,
        ChartType kind,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        string numberFormat)
    {
        var categorySeries = series.FirstOrDefault(item => item.Categories.Count > 0);
        var labels = categorySeries?.Categories
            ?? Enumerable.Range(1, categoryCount)
                .Select(index => index.ToString(CultureInfo.InvariantCulture))
                .ToArray();
        for (var category = 0; category < Math.Min(categoryCount, labels.Count); category++)
        {
            if (kind == ChartType.Horizontal)
            {
                var y = top + plotHeight * ((category + 0.5d) / categoryCount) + 5d;
                sb.Append($"<text x=\"{left - 18:0.#}\" y=\"{y:0.#}\" " +
                    $"text-anchor=\"end\" class=\"chart-axis\">")
                    .Append(WebUtility.HtmlEncode(Truncate(
                        FormatCategoryLabel(labels[category], numberFormat),
                        16)))
                    .Append("</text>");
            }
            else
            {
                var x = left + plotWidth * ((category + 0.5d) / categoryCount);
                sb.Append($"<text x=\"{x:0.#}\" y=\"{top + plotHeight + 24:0.#}\" " +
                    $"text-anchor=\"middle\" class=\"chart-axis\">")
                    .Append(WebUtility.HtmlEncode(Truncate(
                        FormatCategoryLabel(labels[category], numberFormat),
                        12)))
                    .Append("</text>");
            }
        }
    }

    private static void AppendNumericXLabels(
        StringBuilder sb,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        AxisBounds bounds,
        string numberFormat)
    {
        for (var tick = 0; tick <= 4; tick++)
        {
            var ratio = tick / 4d;
            var value = bounds.Minimum + (bounds.Maximum - bounds.Minimum) * ratio;
            var x = left + plotWidth * ratio;
            sb.Append($"<text x=\"{x:0.#}\" y=\"{top + plotHeight + 24:0.#}\" " +
                $"text-anchor=\"middle\" class=\"chart-axis\">" +
                $"{WebUtility.HtmlEncode(FormatChartNumber(value, numberFormat))}</text>");
        }
    }

    private static void AppendAxisTitles(
        StringBuilder sb,
        XElement plotArea,
        IReadOnlyList<XElement> valueAxes,
        ChartType kind,
        double left,
        double top,
        double plotWidth,
        double plotHeight)
    {
        var categoryAxis = plotArea.Elements()
            .FirstOrDefault(axis => axis.Name.LocalName is "catAx" or "dateAx");
        var categoryTitle = AxisTitle(categoryAxis);
        var valueTitle = AxisTitle(valueAxes.FirstOrDefault());
        var secondaryTitle = AxisTitle(valueAxes.Skip(1).FirstOrDefault());
        if (kind is ChartType.Scatter or ChartType.Bubble)
        {
            categoryTitle = valueTitle;
            valueTitle = secondaryTitle;
            secondaryTitle = null;
        }

        if (!string.IsNullOrWhiteSpace(categoryTitle))
        {
            sb.Append($"<text x=\"{left + plotWidth / 2d:0.#}\" " +
                $"y=\"{top + plotHeight + 78:0.#}\" text-anchor=\"middle\" " +
                "class=\"chart-axis-title\">")
                .Append(WebUtility.HtmlEncode(categoryTitle))
                .Append("</text>");
        }

        if (!string.IsNullOrWhiteSpace(valueTitle))
        {
            var centreY = top + plotHeight / 2d;
            sb.Append($"<text x=\"24\" y=\"{centreY:0.#}\" text-anchor=\"middle\" " +
                $"transform=\"rotate(-90 24 {centreY:0.#})\" class=\"chart-axis-title\">")
                .Append(WebUtility.HtmlEncode(valueTitle))
                .Append("</text>");
        }

        if (!string.IsNullOrWhiteSpace(secondaryTitle))
        {
            var centreY = top + plotHeight / 2d;
            var x = left + plotWidth + 54d;
            sb.Append($"<text x=\"{x:0.#}\" y=\"{centreY:0.#}\" text-anchor=\"middle\" " +
                $"transform=\"rotate(90 {x:0.#} {centreY:0.#})\" " +
                "class=\"chart-axis-title chart-secondary-title\">")
                .Append(WebUtility.HtmlEncode(secondaryTitle))
                .Append("</text>");
        }
    }

    private static string AxisTitle(XElement axis)
        => axis?.Element(C + "title")?.Descendants(A + "t")
            .Select(value => value.Value)
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value));

    private static void AppendLegend(
        StringBuilder sb,
        IReadOnlyList<ChartSeries> series,
        string position,
        bool overlay,
        double left,
        double top,
        double plotWidth,
        double plotHeight,
        int columns,
        int rows)
    {
        if (position is "l" or "r")
        {
            var x = position == "l"
                ? Math.Max(26d, left - 158d)
                : left + plotWidth + 34d;
            var visible = Math.Max(1, Math.Min(series.Count, (int)(plotHeight / 28d)));
            for (var index = 0; index < visible; index++)
            {
                var y = top + 22d + index * 28d;
                AppendLegendItem(sb, series[index], x, y, 18);
            }
            return;
        }

        columns = Math.Max(1, columns);
        rows = Math.Max(1, rows);
        var itemWidth = (overlay ? plotWidth - 24d : 882d) / columns;
        var firstRowY = overlay
            ? position == "t" ? top + 26d : top + plotHeight - 20d - (rows - 1) * 24d
            : position == "t"
                ? 59d + 21d
                : 540d - 17d - (rows - 1) * 24d;
        var startX = overlay ? left + 16d : 39d;
        for (var index = 0; index < series.Count; index++)
        {
            var row = index / columns;
            var column = index % columns;
            AppendLegendItem(
                sb,
                series[index],
                startX + column * itemWidth,
                firstRowY + row * 24d,
                Math.Max(8, Math.Min(18, (int)(itemWidth / 10d))));
        }
    }

    private static void AppendLegendItem(
        StringBuilder sb,
        ChartSeries series,
        double x,
        double y,
        int maxCharacters)
    {
        sb.Append($"<circle cx=\"{x + 5d:0.#}\" cy=\"{y - 4d:0.#}\" r=\"6\" " +
            $"fill=\"{series.Colour}\"/>");
        sb.Append($"<text x=\"{x + 17d:0.#}\" y=\"{y:0.#}\" class=\"chart-legend\">")
            .Append(WebUtility.HtmlEncode(Truncate(series.Name, maxCharacters)))
            .Append("</text>");
    }

    private static ChartType DetectChartKind(XElement chartNode)
    {
        var localName = chartNode.Name.LocalName;
        if (localName.Contains("pie", StringComparison.OrdinalIgnoreCase))
            return ChartType.Pie;
        if (localName.Contains("doughnut", StringComparison.OrdinalIgnoreCase))
            return ChartType.Doughnut;
        if (localName.Contains("radar", StringComparison.OrdinalIgnoreCase))
            return ChartType.Radar;
        if (localName.Contains("bubble", StringComparison.OrdinalIgnoreCase))
            return ChartType.Bubble;
        if (localName.Contains("scatter", StringComparison.OrdinalIgnoreCase))
            return ChartType.Scatter;
        if (localName.Contains("area", StringComparison.OrdinalIgnoreCase))
            return ChartType.Area;
        if (localName.Contains("line", StringComparison.OrdinalIgnoreCase))
            return ChartType.Line;
        if (localName.Contains("bar", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(
                (string)chartNode.Element(C + "barDir")?.Attribute("val"),
                "bar",
                StringComparison.Ordinal))
            return ChartType.Horizontal;
        return ChartType.Column;
    }

    private static IReadOnlyList<double> ChartValues(XElement owner, string elementName) =>
        owner.Element(C + elementName)?.Descendants(C + "pt")
            .Select(point => point.Descendants(C + "v").FirstOrDefault()?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Select(value => double.TryParse(
                value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number)
                ? number
                : (double?)null)
            .OfType<double>()
            .ToArray()
        ?? [];

    private static IReadOnlyList<string> ChartTextValues(XElement owner, string elementName) =>
        owner.Element(C + elementName)?.Descendants(C + "pt")
            .Select(point => point.Descendants(C + "v").FirstOrDefault()?.Value)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .ToArray()
        ?? [];

    private static string AxisNumberFormat(XElement axis)
        => axis?.Element(C + "numFmt")?.Attribute("formatCode")?.Value;

    private static bool HasDataLabels(ChartSeries series)
        => series.Labels.HasContent || series.PointLabels.Count > 0;

    private static string DataLabelText(
        ChartSeries series,
        int index,
        double value,
        double? percent = null)
    {
        series.PointLabels.TryGetValue(index, out var point);
        if (point?.Deleted == true)
            return string.Empty;
        if (!string.IsNullOrWhiteSpace(point?.Text))
            return point.Text;

        if (!series.Labels.HasContent && point is null)
            return string.Empty;

        var format = point?.NumberFormat ?? series.Labels.NumberFormat;
        var parts = new List<string>(4);
        if (series.Labels.ShowValue || (point is not null && !series.Labels.HasContent))
        {
            var formattedValue = format?.Contains('%') == true && percent is not null
                ? percent.Value
                : value;
            parts.Add(FormatChartNumber(formattedValue, format));
        }

        if (series.Labels.ShowCategory &&
            index < series.Categories.Count &&
            !string.IsNullOrWhiteSpace(series.Categories[index]))
        {
            parts.Add(series.Categories[index]);
        }

        if (series.Labels.ShowSeriesName)
            parts.Add(series.Name);

        if (series.Labels.ShowPercent)
        {
            var ratio = percent ??
                (series.Values.Sum(Math.Abs) > 0d
                    ? Math.Abs(value) / series.Values.Sum(Math.Abs)
                    : 0d);
            var percentFormat = format?.Contains('%') == true ? format : "0.0%";
            parts.Add(FormatChartNumber(ratio, percentFormat));
        }

        if (parts.Count == 0 && index < series.Categories.Count)
            parts.Add(series.Categories[index]);
        var separator = string.IsNullOrEmpty(series.Labels.Separator)
            ? " · "
            : series.Labels.Separator.Replace("\r", string.Empty)
                .Replace("\n", " · ");
        return string.Join(separator, parts.Where(part => !string.IsNullOrWhiteSpace(part)));
    }

    private static string FormatCategoryLabel(string value, string formatCode)
        => double.TryParse(
               value,
               NumberStyles.Float,
               CultureInfo.InvariantCulture,
               out var number)
            ? FormatChartNumber(number, formatCode)
            : value;

    private static string FormatChartNumber(double value, string formatCode)
    {
        if (!double.IsFinite(value))
            return string.Empty;
        if (string.IsNullOrWhiteSpace(formatCode) ||
            string.Equals(formatCode.Trim(), "General", StringComparison.OrdinalIgnoreCase))
            return value.ToString("0.##", CultureInfo.CurrentCulture);

        var section = formatCode.Split(';')[0];
        var percent = section.Contains('%');
        var displayed = percent ? value * 100d : value;

        if (LooksLikeDateFormat(section) &&
            value is >= -657435d and <= 2958465d)
        {
            try
            {
                var date = DateTime.FromOADate(value);
                var hasTime = section.IndexOfAny(['h', 'H', 's', 'S']) >= 0;
                return hasTime
                    ? date.ToString(
                        section.IndexOfAny(['s', 'S']) >= 0
                            ? "yyyy-MM-dd HH:mm:ss"
                            : "yyyy-MM-dd HH:mm",
                        CultureInfo.CurrentCulture)
                    : date.ToString(
                        section.IndexOfAny(['d', 'D']) >= 0 &&
                        section.IndexOfAny(['m', 'M']) >= 0
                            ? "yyyy-MM-dd"
                            : "yyyy-MM",
                        CultureInfo.CurrentCulture);
            }
            catch (ArgumentException)
            {
                // Fall through to the numeric formatter for a malformed serial date.
            }
        }

        var scientific = section.IndexOfAny(['e', 'E']) >= 0;
        var grouped = section.Contains(',');
        var decimalPoint = section.LastIndexOf('.');
        var requiredDecimals = 0;
        var optionalDecimals = 0;
        if (decimalPoint >= 0 && !scientific)
        {
            for (var index = decimalPoint + 1; index < section.Length; index++)
            {
                if (section[index] == '0')
                {
                    requiredDecimals++;
                    continue;
                }

                if (section[index] == '#')
                {
                    optionalDecimals++;
                    continue;
                }

                if (section[index] is '"' or '\\' or '[' or ']' or ' ')
                    continue;
                break;
            }
        }

        string numberText;
        if (scientific)
        {
            numberText = displayed.ToString("0.##E+0", CultureInfo.CurrentCulture);
        }
        else
        {
            var format = grouped ? "#,##0" : "0";
            if (requiredDecimals > 0 || optionalDecimals > 0)
            {
                format += "." +
                    new string('0', requiredDecimals) +
                    new string('#', optionalDecimals);
            }

            numberText = displayed.ToString(format, CultureInfo.CurrentCulture);
        }

        var currency = section.Contains('¥') ? "¥"
            : section.Contains('￥') ? "￥"
            : section.Contains('€') ? "€"
            : section.Contains('£') ? "£"
            : section.Contains('$') ? "$"
            : string.Empty;
        return currency + numberText + (percent ? "%" : string.Empty);
    }

    private static bool LooksLikeDateFormat(string format)
        => format.IndexOfAny(['y', 'Y']) >= 0 &&
           (format.IndexOfAny(['m', 'M']) >= 0 ||
            format.IndexOfAny(['d', 'D']) >= 0);

    private static double ParsePointCoordinate(string value)
        => double.TryParse(
               value,
               NumberStyles.Float,
               CultureInfo.CurrentCulture,
               out var currentCulture)
            ? currentCulture
            : double.TryParse(
                value,
                NumberStyles.Float,
                CultureInfo.InvariantCulture,
                out var invariant)
                ? invariant
                : 0d;

    private static string ResolveSeriesColour(
        XElement series,
        string fallback,
        Func<XElement, string> resolveColour)
        => ResolveColour(
               series.Element(C + "spPr")?.Element(A + "solidFill"),
               fallback,
               resolveColour)
           ?? fallback;

    private static string ResolveColour(
        XElement fill,
        string fallback,
        Func<XElement, string> resolveColour)
    {
        var resolved = resolveColour?.Invoke(fill);
        if (!string.IsNullOrWhiteSpace(resolved))
            return resolved;

        var srgb = fill?.Element(A + "srgbClr") ?? fill?.Descendants(A + "srgbClr").FirstOrDefault();
        var value = (string)srgb?.Attribute("val");
        if (!string.IsNullOrWhiteSpace(value))
            return "#" + Normalize(value);

        return fallback;
    }

    private static double ValueToY(
        double value,
        double top,
        double plotHeight,
        AxisBounds bounds)
        => top + plotHeight *
            ((bounds.Maximum - value) / (bounds.Maximum - bounds.Minimum));

    private static double ValueToAxisX(
        double value,
        double left,
        double plotWidth,
        AxisBounds bounds)
        => left + plotWidth *
            ((value - bounds.Minimum) / (bounds.Maximum - bounds.Minimum));

    private static (double X, double Y) PolarPoint(
        double centreX,
        double centreY,
        double radius,
        double degrees)
    {
        var radians = degrees * Math.PI / 180d;
        return (
            centreX + radius * Math.Cos(radians),
            centreY + radius * Math.Sin(radians));
    }

    private static string Normalize(string value)
    {
        if (string.IsNullOrEmpty(value))
            return "000000";

        return value.Length >= 6 ? value[..6] : value.PadRight(6, '0');
    }

    private static int ParseInteger(string value, int fallback)
        => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : fallback;

    private static string Truncate(string value, int length)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= length)
            return value ?? string.Empty;

        return value[..Math.Max(0, length - 1)] + "…";
    }

    private readonly record struct AxisBounds(double Minimum, double Maximum);

    private sealed class StackLayout(double[] bases, double[] values)
    {
        internal double[] Bases { get; } = bases;

        internal double[] Values { get; } = values;
    }

    private sealed record ChartGroup(
        ChartType Kind,
        ChartGrouping Grouping,
        IReadOnlyList<ChartSeries> Series,
        int ValueAxisIndex,
        int FirstSliceAngle,
        int HoleSize);

    private enum ChartType
    {
        Column,
        Horizontal,
        Line,
        Area,
        Scatter,
        Bubble,
        Radar,
        Pie,
        Doughnut,
    }

    private enum ChartGrouping
    {
        Standard,
        Stacked,
        PercentStacked,
    }

    private sealed record ChartLabels(
        bool ShowValue,
        bool ShowCategory,
        bool ShowSeriesName,
        bool ShowPercent,
        string Position,
        string NumberFormat,
        string Separator)
    {
        internal static ChartLabels Empty { get; } =
            new(false, false, false, false, null, null, null);

        internal bool HasContent =>
            ShowValue || ShowCategory || ShowSeriesName || ShowPercent;
    }

    private sealed record ChartPointLabel(
        bool Deleted,
        string Text,
        string NumberFormat);

    private sealed record ChartSeries(
        string Name,
        string Colour,
        IReadOnlyList<string> Categories,
        IReadOnlyList<double> Values,
        ChartLabels Labels,
        IReadOnlyDictionary<int, string> PointColours,
        IReadOnlyDictionary<int, ChartPointLabel> PointLabels,
        IReadOnlyList<double> XValues,
        IReadOnlyList<double> BubbleSizes,
        IReadOnlyDictionary<int, double> PointExplosions,
        IReadOnlyList<ChartTrendline> Trendlines,
        string ScatterStyle);

    private sealed record ChartTrendline(
        string Type,
        int Order,
        int Period,
        int Forward,
        int Backward,
        string Colour);
}
