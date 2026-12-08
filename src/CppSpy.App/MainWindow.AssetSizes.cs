using CppSpy.App.Views;
using CppSpy.Core.Assets;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task SizeAndDuplicatesAsync()
    {
        if (_ws is null) return;
        var workspace = _ws;
        if (await LoadAssetsAsync() is not { } loaded || workspace != _ws) return;
        var rows = loaded.Catalog.Rows;
        SetBusy(true, "measuring assets and hashing duplicates...");
        var report = await Task.Run(() => AssetSizeReport.Build(rows, null, CancellationToken.None));
        if (workspace != _ws) return;
        SetBusy(false, $"measured {report.Objects:N0} object(s) from {loaded.Title}");
        OpenDoc($"asset-sizes:{loaded.Title}", () =>
        {
            var view = new SizeReportView(report);
            return (view, $"Asset Sizes ({loaded.Title})");
        }, preview: false);
    }
}
