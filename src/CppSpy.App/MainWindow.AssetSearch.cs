using CppSpy.App.Dialogs;
using CppSpy.Core.Assets;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task FindInAssetsAsync()
    {
        if (_ws is null) return;
        var workspace = _ws;
        if (await LoadAssetsAsync() is not { } loaded || workspace != _ws) return;
        var catalog = loaded.Catalog;
        var rows = new Dictionary<(string File, long PathId), AssetRow>();
        foreach (var row in catalog.Rows) rows.TryAdd((row.File, row.Object.PathId), row);
        bool Open(AssetSearchHit hit)
        {
            if (!rows.TryGetValue((hit.File, hit.PathId), out var row)) return false;
            if (row.TypeName is "GameObject" or "Transform") OpenHierarchy(row, catalog);
            else OpenAssetBrowser(loaded, null);
            return true;
        }
        new FindInAssetsDialog(this, catalog.Rows, workspace.Il2Cpp, Open).Show();
    }
}
