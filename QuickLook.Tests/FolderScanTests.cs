using QuickLook.Plugin.InfoPanel;
using System.IO;

namespace QuickLook.Tests;

internal class FolderScanTests
{
    public void CountsNestedFoldersEmptyFilesAndUnicodeNames()
    {
        var root = Directory.CreateTempSubdirectory("ql-count-");
        try
        {
            for (int i = 0; i < 8; i++)
            {
                var child = root.CreateSubdirectory($"测试 {i}");
                child.CreateSubdirectory("empty");
                File.WriteAllBytes(Path.Combine(child.FullName, "a"), new byte[i]);
            }
            foreach (bool parallel in new[] { false, true })
            {
                var result = FolderScan.Count(root.FullName, () => false, parallel);
                Assert.Equal(new FolderTotals(16, 8, 28), result, "same totals including empty directories");
            }
        }
        finally { root.Delete(true); }
    }

    public void StopsBeforePublishingPartialTotals()
    {
        int calls = 0;
        var totals = FolderScan.Count(System.AppContext.BaseDirectory, () => ++calls > 2, false);
        Assert.Equal(default(FolderTotals), totals, "cancelled");
        Assert.True(calls > 2, "checked during traversal");
    }
}
