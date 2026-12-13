using QuickLook.Plugin.CsvViewer;
using System;
using System.Threading;

namespace QuickLook.Tests;

internal class CsvSearchTests
{
    public void MatchesOnlyDisplayedDataInReadingOrder()
    {
        string[][] rows = [["1", "A1", "a1"], ["2", "a1"], ["3", "", null, "a1"]];
        var matches = CsvSearch.Find(rows, 3, "1", false, default);
        Assert.Equal(3, matches.Count, "skip row numbers and cells beyond the grid");
        Assert.Equal((0, 1), matches[0], "first cell");
        Assert.Equal((0, 2), matches[1], "second cell");
        Assert.Equal((1, 1), matches[2], "short row");
        Assert.Equal(1, CsvSearch.Find(rows, 3, "A1", true, default).Count, "case sensitive");
        Assert.Equal(3, CsvSearch.Find(rows, 3, "A1", false, default).Count, "case insensitive");
    }

    public void SupersededSearchStopsBeforeScanningRows()
    {
        Assert.Throws<OperationCanceledException>(
            () => CsvSearch.Find([["1", "old"]], 2, "old", false, new CancellationToken(true)),
            "cancelled search");
    }
}
