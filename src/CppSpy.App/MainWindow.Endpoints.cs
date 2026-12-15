using CppSpy.App.Dialogs;
using CppSpy.Core;
using CppSpy.Core.Analysis;
using CppSpy.Core.Assets;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task ExportEndpointsAsync()
    {
        if (_ws is null) return;
        var rows = _loadedAssets is { } loaded && loaded.Workspace == _ws ? loaded.Catalog.Rows : null;
        var dialog = new ListChoiceDialog("Network endpoints", "choose a format for the endpoints report:", ["Markdown report", "CSV"]) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        if (dialog.Selected == "CSV")
            await ExportTextAsync("endpoints.csv", "network endpoints", "CSV (*.csv)|*.csv|All files (*.*)|*.*", source => EndpointReport.Csv(ScanEndpoints(source, rows)));
        else
            await ExportTextAsync("endpoints.md", "network endpoints", "Markdown (*.md)|*.md|All files (*.*)|*.*", source => EndpointReport.Markdown(ScanEndpoints(source, rows)));
    }

    private static List<EndpointHit> ScanEndpoints(Workspace workspace, IReadOnlyList<AssetRow>? rows)
    {
        var texts = rows is null ? null : AssetTexts.Collect(rows, workspace.Il2Cpp, AssetTexts.DefaultLimit, null, CancellationToken.None).Texts;
        return EndpointScanner.Scan(workspace.Image, workspace.EnsureUsages(), texts, CancellationToken.None);
    }
}
