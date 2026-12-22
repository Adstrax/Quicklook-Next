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
using System.Xml.Linq;

namespace QuickLook.Tests;

internal class OfficeChartRendererTests
{
    public void PieChartRendersSlicesAndDataPointColours()
    {
        var svg = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart>
                <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Share</a:t></a:r></a:p>
                </c:rich></c:tx></c:title>
                <c:plotArea><c:pieChart>
                  <c:ser>
                    <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Traffic</c:v></c:pt>
                    </c:strCache></c:strRef></c:tx>
                    <c:dPt><c:idx val="0"/><c:spPr><a:solidFill><a:srgbClr val="112233"/>
                    </a:solidFill></c:spPr></c:dPt>
                    <c:dPt><c:idx val="1"/><c:spPr><a:solidFill><a:srgbClr val="445566"/>
                    </a:solidFill></c:spPr></c:dPt>
                    <c:dLbls><c:showVal val="1"/></c:dLbls>
                    <c:cat><c:strLit>
                      <c:pt idx="0"><c:v>Direct</c:v></c:pt>
                      <c:pt idx="1"><c:v>Search</c:v></c:pt>
                    </c:strLit></c:cat>
                    <c:val><c:numLit>
                      <c:pt idx="0"><c:v>3</c:v></c:pt>
                      <c:pt idx="1"><c:v>1</c:v></c:pt>
                    </c:numLit></c:val>
                  </c:ser>
                </c:pieChart></c:plotArea>
              </c:chart>
            </c:chartSpace>
            """));

        Assert.True(svg.Contains("data-chart-kind=\"pie\"", System.StringComparison.Ordinal),
            "pie charts use the pie renderer");
        Assert.Equal(
            2,
            System.Text.RegularExpressions.Regex.Matches(svg, "data-chart=\"slice\"").Count,
            "each pie value becomes a slice");
        Assert.True(
            svg.Contains("fill=\"#112233\"", System.StringComparison.Ordinal) &&
            svg.Contains("fill=\"#445566\"", System.StringComparison.Ordinal),
            "per-point chart colours are preserved");
        Assert.True(svg.Contains(">Share<", System.StringComparison.Ordinal),
            "the chart title is rendered");
    }

    public void DoughnutChartUsesAPunchedCentre()
    {
        var svg = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea><c:doughnutChart>
                <c:ser>
                  <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Pipeline</c:v></c:pt>
                  </c:strCache></c:strRef></c:tx>
                  <c:cat><c:strLit>
                    <c:pt idx="0"><c:v>Won</c:v></c:pt>
                    <c:pt idx="1"><c:v>Open</c:v></c:pt>
                  </c:strLit></c:cat>
                  <c:val><c:numLit>
                    <c:pt idx="0"><c:v>7</c:v></c:pt>
                    <c:pt idx="1"><c:v>5</c:v></c:pt>
                  </c:numLit></c:val>
                </c:ser>
              </c:doughnutChart></c:plotArea></c:chart>
            </c:chartSpace>
            """));

        Assert.True(svg.Contains("data-chart-kind=\"doughnut\"", System.StringComparison.Ordinal),
            "doughnut charts are distinguished from pies");
        Assert.True(svg.Contains("fill=\"#FFFFFF\"", System.StringComparison.Ordinal),
            "the doughnut centre is cut out");
    }

    public void LineAndAreaChartsKeepTheirGeometry()
    {
        var line = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea><c:lineChart>
                <c:ser>
                  <c:spPr><a:solidFill><a:srgbClr val="C00000"/></a:solidFill></c:spPr>
                  <c:cat><c:strLit>
                    <c:pt idx="0"><c:v>Jan</c:v></c:pt>
                    <c:pt idx="1"><c:v>Feb</c:v></c:pt>
                  </c:strLit></c:cat>
                  <c:val><c:numLit>
                    <c:pt idx="0"><c:v>2</c:v></c:pt>
                    <c:pt idx="1"><c:v>6</c:v></c:pt>
                  </c:numLit></c:val>
                </c:ser>
              </c:lineChart></c:plotArea></c:chart>
            </c:chartSpace>
            """));
        var area = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea><c:areaChart>
                <c:ser>
                  <c:spPr><a:solidFill><a:srgbClr val="00B050"/></a:solidFill></c:spPr>
                  <c:cat><c:strLit>
                    <c:pt idx="0"><c:v>Q1</c:v></c:pt>
                    <c:pt idx="1"><c:v>Q2</c:v></c:pt>
                  </c:strLit></c:cat>
                  <c:val><c:numLit>
                    <c:pt idx="0"><c:v>3</c:v></c:pt>
                    <c:pt idx="1"><c:v>5</c:v></c:pt>
                  </c:numLit></c:val>
                </c:ser>
              </c:areaChart></c:plotArea></c:chart>
            </c:chartSpace>
            """));

        Assert.True(
            line.Contains("<polyline", System.StringComparison.Ordinal) &&
            line.Contains("stroke=\"#C00000\"", System.StringComparison.Ordinal),
            "line charts keep their line geometry and colour");
        Assert.True(
            area.Contains("data-chart-kind=\"area\"", System.StringComparison.Ordinal) &&
            area.Contains("fill-opacity=\"0.34\"", System.StringComparison.Ordinal) &&
            area.Contains("fill=\"#00B050\"", System.StringComparison.Ordinal),
            "area charts render a filled polygon");
    }

    public void ComboChartRendersBothGroupsAndAxisTitles()
    {
        var svg = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart>
                <c:plotArea>
                  <c:barChart>
                    <c:barDir val="col"/><c:grouping val="clustered"/>
                    <c:ser>
                      <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Revenue</c:v></c:pt>
                      </c:strCache></c:strRef></c:tx>
                      <c:cat><c:strLit>
                        <c:pt idx="0"><c:v>Jan</c:v></c:pt>
                        <c:pt idx="1"><c:v>Feb</c:v></c:pt>
                      </c:strLit></c:cat>
                      <c:val><c:numLit>
                        <c:pt idx="0"><c:v>10</c:v></c:pt>
                        <c:pt idx="1"><c:v>16</c:v></c:pt>
                      </c:numLit></c:val>
                    </c:ser>
                  </c:barChart>
                  <c:lineChart>
                    <c:grouping val="standard"/>
                    <c:ser>
                      <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Target</c:v></c:pt>
                      </c:strCache></c:strRef></c:tx>
                      <c:spPr><a:solidFill><a:srgbClr val="C00000"/></a:solidFill></c:spPr>
                      <c:cat><c:strLit>
                        <c:pt idx="0"><c:v>Jan</c:v></c:pt>
                        <c:pt idx="1"><c:v>Feb</c:v></c:pt>
                      </c:strLit></c:cat>
                      <c:val><c:numLit>
                        <c:pt idx="0"><c:v>12</c:v></c:pt>
                        <c:pt idx="1"><c:v>15</c:v></c:pt>
                      </c:numLit></c:val>
                    </c:ser>
                  </c:lineChart>
                  <c:catAx>
                    <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Month</a:t></a:r>
                    </a:p></c:rich></c:tx></c:title>
                  </c:catAx>
                  <c:valAx>
                    <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Revenue</a:t></a:r>
                    </a:p></c:rich></c:tx></c:title>
                  </c:valAx>
                </c:plotArea>
              </c:chart>
            </c:chartSpace>
            """));

        Assert.True(svg.Contains("data-chart-kind=\"combo\"", System.StringComparison.Ordinal),
            "combo charts identify both plot groups");
        Assert.True(svg.Contains("data-chart=\"column\"", System.StringComparison.Ordinal),
            "the column portion of a combo chart is retained");
        Assert.True(svg.Contains("<polyline", System.StringComparison.Ordinal),
            "the line portion of a combo chart is retained");
        Assert.True(
            svg.Contains(">Month<", System.StringComparison.Ordinal) &&
            svg.Contains(">Revenue<", System.StringComparison.Ordinal),
            "category and value axis titles are rendered");
    }

    public void StackedChartUsesCumulativeValues()
    {
        var svg = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea><c:barChart>
                <c:barDir val="col"/><c:grouping val="stacked"/>
                <c:ser>
                  <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>East</c:v></c:pt>
                  </c:strCache></c:strRef></c:tx>
                  <c:val><c:numLit>
                    <c:pt idx="0"><c:v>3</c:v></c:pt>
                    <c:pt idx="1"><c:v>4</c:v></c:pt>
                  </c:numLit></c:val>
                </c:ser>
                <c:ser>
                  <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>West</c:v></c:pt>
                  </c:strCache></c:strRef></c:tx>
                  <c:val><c:numLit>
                    <c:pt idx="0"><c:v>2</c:v></c:pt>
                    <c:pt idx="1"><c:v>6</c:v></c:pt>
                  </c:numLit></c:val>
                </c:ser>
              </c:barChart></c:plotArea></c:chart>
            </c:chartSpace>
            """));

        Assert.Equal(
            4,
            System.Text.RegularExpressions.Regex.Matches(svg, "data-chart=\"column\"").Count,
            "every stacked data point is drawn");
        Assert.True(svg.Contains("data-chart-kind=\"column\"", System.StringComparison.Ordinal),
            "stacked columns use the shared column renderer");
    }

    public void ScatterChartUsesIndependentNumericAxes()
    {
        var svg = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea>
                <c:scatterChart>
                  <c:scatterStyle val="lineMarker"/>
                  <c:ser>
                    <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Sample</c:v></c:pt>
                    </c:strCache></c:strRef></c:tx>
                    <c:xVal><c:numLit>
                      <c:pt idx="0"><c:v>1</c:v></c:pt>
                      <c:pt idx="1"><c:v>3</c:v></c:pt>
                    </c:numLit></c:xVal>
                    <c:yVal><c:numLit>
                      <c:pt idx="0"><c:v>2</c:v></c:pt>
                      <c:pt idx="1"><c:v>8</c:v></c:pt>
                    </c:numLit></c:yVal>
                  </c:ser>
                </c:scatterChart>
                <c:valAx>
                  <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Input</a:t></a:r>
                  </a:p></c:rich></c:tx></c:title>
                </c:valAx>
                <c:valAx>
                  <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Output</a:t></a:r>
                  </a:p></c:rich></c:tx></c:title>
                </c:valAx>
              </c:plotArea></c:chart>
            </c:chartSpace>
            """));

        Assert.True(svg.Contains("data-chart-kind=\"scatter\"", System.StringComparison.Ordinal),
            "scatter charts have their own chart kind");
        Assert.True(svg.Contains("<polyline", System.StringComparison.Ordinal),
            "line-marker scatter series keep their connecting line");
        Assert.Equal(
            2,
            System.Text.RegularExpressions.Regex.Matches(svg, "data-chart=\"scatter-point\"").Count,
            "each numeric x/y pair becomes a marker");
        Assert.True(
            svg.Contains(">Input<", System.StringComparison.Ordinal) &&
            svg.Contains(">Output<", System.StringComparison.Ordinal),
            "both numeric axes retain their titles");
    }

    public void ComboChartHonoursASecondaryValueAxis()
    {
        var svg = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea>
                <c:barChart>
                  <c:barDir val="col"/><c:grouping val="clustered"/>
                  <c:axId val="100"/><c:axId val="200"/>
                  <c:ser>
                    <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Revenue</c:v></c:pt>
                    </c:strCache></c:strRef></c:tx>
                    <c:val><c:numLit>
                      <c:pt idx="0"><c:v>20</c:v></c:pt>
                      <c:pt idx="1"><c:v>30</c:v></c:pt>
                    </c:numLit></c:val>
                  </c:ser>
                </c:barChart>
                <c:lineChart>
                  <c:grouping val="standard"/>
                  <c:axId val="100"/><c:axId val="300"/>
                  <c:ser>
                    <c:tx><c:strRef><c:strCache><c:pt idx="0"><c:v>Target</c:v></c:pt>
                    </c:strCache></c:strRef></c:tx>
                    <c:val><c:numLit>
                      <c:pt idx="0"><c:v>0.75</c:v></c:pt>
                      <c:pt idx="1"><c:v>0.85</c:v></c:pt>
                    </c:numLit></c:val>
                  </c:ser>
                </c:lineChart>
                <c:catAx><c:axId val="100"/></c:catAx>
                <c:valAx>
                  <c:axId val="200"/>
                  <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Revenue</a:t></a:r>
                  </a:p></c:rich></c:tx></c:title>
                </c:valAx>
                <c:valAx>
                  <c:axId val="300"/>
                  <c:scaling><c:min val="0"/><c:max val="1"/></c:scaling>
                  <c:title><c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Target</a:t></a:r>
                  </a:p></c:rich></c:tx></c:title>
                </c:valAx>
              </c:plotArea></c:chart>
            </c:chartSpace>
            """));

        Assert.True(
            svg.Contains("chart-secondary-axis-line", System.StringComparison.Ordinal),
            "the secondary value axis receives its own scale on the right");
        Assert.True(
            svg.Contains("chart-secondary-title", System.StringComparison.Ordinal) &&
            svg.Contains(">Target<", System.StringComparison.Ordinal),
            "the secondary axis title is retained");
        Assert.True(
            svg.Contains(">1</text>", System.StringComparison.Ordinal),
            "a fixed secondary-axis maximum from the chart part is respected");
    }

    public void DataLabelsUseChartNumberFormatsAndPositions()
    {
        var svg = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea>
                <c:barChart>
                  <c:barDir val="col"/><c:grouping val="clustered"/>
                  <c:ser>
                    <c:dLbls>
                      <c:numFmt formatCode="&quot;$&quot;#,##0.00" sourceLinked="0"/>
                      <c:showVal val="1"/><c:dLblPos val="inEnd"/>
                    </c:dLbls>
                    <c:val><c:numLit>
                      <c:pt idx="0"><c:v>1000</c:v></c:pt>
                      <c:pt idx="1"><c:v>1250</c:v></c:pt>
                    </c:numLit></c:val>
                  </c:ser>
                </c:barChart>
                <c:valAx>
                  <c:numFmt formatCode="&quot;$&quot;#,##0.00" sourceLinked="0"/>
                </c:valAx>
              </c:plotArea></c:chart>
            </c:chartSpace>
            """));

        Assert.True(
            svg.Contains("data-label-position=\"inEnd\"", System.StringComparison.Ordinal) &&
            svg.Contains("chart-data-inverse", System.StringComparison.Ordinal),
            "data labels respect the authored inside-end position");
        Assert.True(
            svg.Contains("$1,000.00", System.StringComparison.Ordinal),
            "data and axis labels use the chart number format");
    }

    public void PieLabelsCanCombineCategoryPercentAndSeparator()
    {
        var svg = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea><c:pieChart>
                <c:ser>
                  <c:dLbls>
                    <c:numFmt formatCode="0.0%" sourceLinked="0"/>
                    <c:showCatName val="1"/><c:showPercent val="1"/>
                    <c:separator> | </c:separator><c:dLblPos val="outEnd"/>
                  </c:dLbls>
                  <c:cat><c:strLit>
                    <c:pt idx="0"><c:v>Direct</c:v></c:pt>
                    <c:pt idx="1"><c:v>Search</c:v></c:pt>
                  </c:strLit></c:cat>
                  <c:val><c:numLit>
                    <c:pt idx="0"><c:v>3</c:v></c:pt>
                    <c:pt idx="1"><c:v>1</c:v></c:pt>
                  </c:numLit></c:val>
                </c:ser>
              </c:pieChart></c:plotArea></c:chart>
            </c:chartSpace>
            """));

        Assert.True(
            svg.Contains("Direct | 75.0%", System.StringComparison.Ordinal),
            "pie labels combine category, percent and the authored separator");
        Assert.True(
            svg.Contains("chart-pie-label-outside", System.StringComparison.Ordinal) &&
            svg.Contains("data-label-position=\"outEnd\"", System.StringComparison.Ordinal),
            "outside-end pie labels use the readable outside style");
    }

    public void PointLabelsCanOverrideFormatsShowTextAndHideLabels()
    {
        var svg = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea><c:barChart>
                <c:ser>
                  <c:dLbls>
                    <c:numFmt formatCode="0.0" sourceLinked="0"/>
                    <c:showVal val="1"/>
                  </c:dLbls>
                  <c:dLbl><c:idx val="0"/>
                    <c:numFmt formatCode="0.0%" sourceLinked="0"/>
                  </c:dLbl>
                  <c:dLbl><c:idx val="1"/>
                    <c:tx><c:rich><a:bodyPr/><a:p><a:r><a:t>Chosen</a:t></a:r>
                    </a:p></c:rich></c:tx>
                  </c:dLbl>
                  <c:dLbl><c:idx val="2"/><c:delete val="1"/></c:dLbl>
                  <c:val><c:numLit>
                    <c:pt idx="0"><c:v>0.125</c:v></c:pt>
                    <c:pt idx="1"><c:v>0.5</c:v></c:pt>
                    <c:pt idx="2"><c:v>0.375</c:v></c:pt>
                  </c:numLit></c:val>
                </c:ser>
              </c:barChart></c:plotArea></c:chart>
            </c:chartSpace>
            """));

        Assert.True(
            svg.Contains(">12.5%</text>", System.StringComparison.Ordinal),
            "a point label can override the series number format");
        Assert.True(
            svg.Contains(">Chosen</text>", System.StringComparison.Ordinal),
            "custom point text replaces the generated value label");
        Assert.False(
            svg.Contains(">37.5%</text>", System.StringComparison.Ordinal) ||
            svg.Contains(">0.4</text>", System.StringComparison.Ordinal),
            "a deleted point label is omitted");
    }

    public void LegendsHonourPositionOverlayAndVisibility()
    {
        const string chartTemplate =
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:spPr><a:solidFill><a:srgbClr val="ABCDEF"/></a:solidFill></c:spPr>
              <c:chart><c:plotArea><c:barChart>
                <c:ser>
                  <c:tx><c:v>Alpha</c:v></c:tx>
                  <c:val><c:numLit><c:pt idx="0"><c:v>1</c:v></c:pt>
                    <c:pt idx="1"><c:v>2</c:v></c:pt></c:numLit></c:val>
                </c:ser>
                <c:ser>
                  <c:tx><c:v>Beta</c:v></c:tx>
                  <c:val><c:numLit><c:pt idx="0"><c:v>2</c:v></c:pt>
                    <c:pt idx="1"><c:v>3</c:v></c:pt></c:numLit></c:val>
                </c:ser>
              </c:barChart></c:plotArea>{0}</c:chart>
            </c:chartSpace>
            """;

        var left = OfficeChartRenderer.Render(Parse(
            string.Format(chartTemplate, "<c:legend><c:legendPos val=\"l\"/></c:legend>")));
        var topRight = OfficeChartRenderer.Render(Parse(
            string.Format(chartTemplate, "<c:legend><c:legendPos val=\"tr\"/></c:legend>")));
        var overlay = OfficeChartRenderer.Render(Parse(
            string.Format(
                chartTemplate,
                "<c:legend><c:legendPos val=\"t\"/><c:overlay val=\"1\"/></c:legend>")));
        var hidden = OfficeChartRenderer.Render(Parse(
            string.Format(
                chartTemplate,
                "<c:legend><c:legendPos val=\"b\"/><c:delete val=\"1\"/></c:legend>")));

        Assert.True(
            left.Contains("fill=\"#ABCDEF\"", StringComparison.Ordinal),
            "the chart-space background fill is rendered");
        Assert.True(
            left.Contains(">Alpha<", StringComparison.Ordinal) &&
            left.Contains(">Beta<", StringComparison.Ordinal) &&
            left.Contains("cx=\"107\"", StringComparison.Ordinal),
            "a left legend uses the dedicated left-side legend lane");
        Assert.True(
            topRight.Contains("cy=\"76\"", StringComparison.Ordinal),
            "the Office top-right legend position is rendered at the top");
        Assert.True(
            overlay.Contains("cy=\"94\"", StringComparison.Ordinal),
            "an overlay legend stays inside the plot area");
        Assert.False(
            hidden.Contains("class=\"chart-legend\"", StringComparison.Ordinal),
            "a deleted chart legend is omitted");
    }

    public void PieExplosionAndDoughnutHoleRetainAuthoredValues()
    {
        var pie = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea><c:pieChart>
                <c:firstSliceAng val="90"/>
                <c:ser>
                  <c:dPt><c:idx val="0"/><c:explosion val="25"/></c:dPt>
                  <c:val><c:numLit><c:pt idx="0"><c:v>3</c:v></c:pt>
                    <c:pt idx="1"><c:v>1</c:v></c:pt></c:numLit></c:val>
                </c:ser>
              </c:pieChart></c:plotArea></c:chart>
            </c:chartSpace>
            """));
        var doughnut = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea><c:doughnutChart>
                <c:holeSize val="65"/>
                <c:ser><c:val><c:numLit><c:pt idx="0"><c:v>4</c:v></c:pt>
                  <c:pt idx="1"><c:v>6</c:v></c:pt></c:numLit></c:val></c:ser>
              </c:doughnutChart></c:plotArea></c:chart>
            </c:chartSpace>
            """));

        Assert.True(
            pie.Contains("data-explosion=\"25\"", StringComparison.Ordinal) &&
            pie.Contains("<path", StringComparison.Ordinal),
            "an exploded pie slice retains its authored explosion distance");
        Assert.True(
            doughnut.Contains("data-hole-size=\"65\"", StringComparison.Ordinal),
            "the authored doughnut hole size is retained");
    }

    public void BubbleChartsAndTrendlinesRetainNumericSizeAndFit()
    {
        var svg = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea>
                <c:bubbleChart>
                  <c:ser>
                    <c:tx><c:v>Bubbles</c:v></c:tx>
                    <c:dLbls><c:showVal val="1"/></c:dLbls>
                    <c:xVal><c:numLit><c:pt idx="0"><c:v>1</c:v></c:pt>
                      <c:pt idx="1"><c:v>2</c:v></c:pt>
                      <c:pt idx="2"><c:v>3</c:v></c:pt></c:numLit></c:xVal>
                    <c:yVal><c:numLit><c:pt idx="0"><c:v>4</c:v></c:pt>
                      <c:pt idx="1"><c:v>8</c:v></c:pt>
                      <c:pt idx="2"><c:v>12</c:v></c:pt></c:numLit></c:yVal>
                    <c:bubbleSize><c:numLit><c:pt idx="0"><c:v>4</c:v></c:pt>
                      <c:pt idx="1"><c:v>16</c:v></c:pt>
                      <c:pt idx="2"><c:v>9</c:v></c:pt></c:numLit></c:bubbleSize>
                    <c:trendline><c:trendlineType val="linear"/></c:trendline>
                    <c:trendline><c:trendlineType val="movingAvg"/>
                      <c:period val="2"/></c:trendline>
                  </c:ser>
                </c:bubbleChart>
                <c:valAx><c:axId val="10"/></c:valAx>
                <c:valAx><c:axId val="20"/></c:valAx>
              </c:plotArea></c:chart>
            </c:chartSpace>
            """));

        Assert.True(
            svg.Contains("data-chart-kind=\"bubble\"", StringComparison.Ordinal) &&
            System.Text.RegularExpressions.Regex.Matches(
                svg,
                "data-chart=\"bubble\"").Count == 3,
            "every bubble becomes a sized marker");
        Assert.True(
            svg.Contains("data-bubble-size=\"16\"", StringComparison.Ordinal) &&
            svg.Contains(">8</text>", StringComparison.Ordinal),
            "bubble magnitude and its data label are retained");
        Assert.True(
            svg.Contains("data-trendline=\"linear\"", StringComparison.Ordinal) &&
            svg.Contains("data-trendline=\"movingAvg\"", StringComparison.Ordinal) &&
            svg.Contains("class=\"chart-trendline\"", StringComparison.Ordinal),
            "linear and moving-average trendlines are rendered");
    }

    public void RadarChartsRenderCategoriesAndSeriesPolygons()
    {
        var svg = OfficeChartRenderer.Render(Parse(
            """
            <c:chartSpace
                xmlns:c="http://schemas.openxmlformats.org/drawingml/2006/chart"
                xmlns:a="http://schemas.openxmlformats.org/drawingml/2006/main">
              <c:chart><c:plotArea><c:radarChart>
                <c:radarStyle val="marker"/>
                <c:ser>
                  <c:tx><c:v>Coverage</c:v></c:tx>
                  <c:cat><c:strLit>
                    <c:pt idx="0"><c:v>Speed</c:v></c:pt>
                    <c:pt idx="1"><c:v>Quality</c:v></c:pt>
                    <c:pt idx="2"><c:v>Value</c:v></c:pt>
                  </c:strLit></c:cat>
                  <c:val><c:numLit>
                    <c:pt idx="0"><c:v>3</c:v></c:pt>
                    <c:pt idx="1"><c:v>5</c:v></c:pt>
                    <c:pt idx="2"><c:v>4</c:v></c:pt>
                  </c:numLit></c:val>
                </c:ser>
              </c:radarChart></c:plotArea></c:chart>
            </c:chartSpace>
            """));

        Assert.True(
            svg.Contains("data-chart-kind=\"radar\"", StringComparison.Ordinal) &&
            svg.Contains("data-chart=\"radar\"", StringComparison.Ordinal),
            "radar data is rendered as a polar polygon");
        Assert.True(
            svg.Contains(">Speed</text>", StringComparison.Ordinal) &&
            svg.Contains(">Quality</text>", StringComparison.Ordinal) &&
            svg.Contains(">Value</text>", StringComparison.Ordinal),
            "radar category labels follow the polar axes");
    }

    private static XDocument Parse(string xml) => XDocument.Parse(xml);
}
