using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class AssetSizeReportTests
{
    private static readonly byte[] Same = new Writer().Prefixed("dup").I32(3).Raw(Bytes("abc")).Pad4().ToArray();
    private static readonly byte[] Other = new Writer().Prefixed("other").I32(5).Raw(Bytes("hello")).Pad4().ToArray();

    private static AssetCatalog Catalog() =>
        AssetCatalog.Load([("assets/bin/Data/level0", BuildSerialized(17, [(49, false)], [(1, 0, Same), (2, 0, Same), (3, 0, Other)]))]);

    [Fact]
    public void GroupsTotalsByTypeAndFile()
    {
        var report = AssetSizeReport.Build(Catalog().Rows, null, CancellationToken.None);

        Assert.Equal(3, report.Objects);
        Assert.Equal(Same.Length * 2 + Other.Length, report.TotalBytes);
        var type = Assert.Single(report.ByType);
        Assert.Equal(3, type.Count);
        Assert.Equal(report.TotalBytes, type.Bytes);
        var file = Assert.Single(report.ByFile);
        Assert.Equal(3, file.Count);
        Assert.Equal(report.TotalBytes, file.Bytes);
    }

    [Fact]
    public void ListsLargestObjectsFirst()
    {
        var report = AssetSizeReport.Build(Catalog().Rows, null, CancellationToken.None, top: 2);

        Assert.Equal(2, report.Largest.Count);
        Assert.True(Other.Length > Same.Length);
        Assert.Equal(3, report.Largest[0].PathId);
        Assert.Equal(Other.Length, report.Largest[0].Bytes);
        Assert.Equal(Same.Length, report.Largest[1].Bytes);
    }

    [Fact]
    public void FindsIdenticalContentAndCountsTheWaste()
    {
        var report = AssetSizeReport.Build(Catalog().Rows, null, CancellationToken.None);

        Assert.Equal(2, report.Duplicates.Count);
        Assert.All(report.Duplicates, line =>
        {
            Assert.Equal(2, line.Count);
            Assert.Equal(Same.Length, line.Bytes);
            Assert.Equal(Same.Length, line.Wasted);
        });
        Assert.DoesNotContain(report.Duplicates, line => line.PathId == 3);
    }
}
