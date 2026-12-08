using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class AssetBatchExportTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-batch-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static byte[] TextAssetFile() =>
        BuildSerialized(17, [(49, false)], [(1, 0, new Writer().Prefixed("hi").I32(3).Raw(Bytes("xyz")).Pad4().ToArray())]);

    [Fact]
    public void TextAssetGoesIntoTheTextFolder()
    {
        var catalog = AssetCatalog.Load([("level0", TextAssetFile())]);

        var summary = AssetBatchExport.Run(catalog.Rows, catalog, _folder, null, CancellationToken.None);

        Assert.Equal(1, summary.Written);
        Assert.Equal(1, summary.Attempted);
        Assert.False(summary.Cancelled);
        Assert.Empty(summary.Failures);
        Assert.Null(summary.ReportPath);
        Assert.Single(Directory.GetFiles(Path.Combine(_folder, "text")));
    }

    [Fact]
    public void UnsupportedObjectsAreReportedWithAReason()
    {
        var catalog = AssetCatalog.Load([("level0", TextAssetFile())]);
        var rows = new List<AssetRow> { catalog.Rows[0], catalog.Rows[0] with { TypeName = "Transform" } };

        var summary = AssetBatchExport.Run(rows, catalog, _folder, null, CancellationToken.None);

        Assert.Equal(1, summary.Written);
        var failure = Assert.Single(summary.Failures);
        Assert.Equal("Transform objects cannot be exported", failure.Reason);
        Assert.NotNull(summary.ReportPath);
        Assert.Contains("Transform objects cannot be exported", File.ReadAllText(summary.ReportPath!));
    }

    [Fact]
    public void CancelledRunWritesNothing()
    {
        var catalog = AssetCatalog.Load([("level0", TextAssetFile())]);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        var summary = AssetBatchExport.Run(catalog.Rows, catalog, _folder, null, cancel.Token);

        Assert.True(summary.Cancelled);
        Assert.Equal(0, summary.Attempted);
        Assert.Equal(0, summary.Written);
    }
}
