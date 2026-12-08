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
        ShowFindInAssets(loaded, null);
    }

    private async Task FindAssetsForLiteralAsync(int index)
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var workspace = _ws;
        string text = program.Meta.GetStringLiteral(index);
        if (text.Length == 0)
        {
            StatusState.Text = $"string literal #{index} is empty";
            return;
        }
        if (await LoadAssetsAsync() is not { } loaded || workspace != _ws) return;
        ShowFindInAssets(loaded, text);
    }

    private void ShowFindInAssets(LoadedAssets loaded, string? query)
    {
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
        new FindInAssetsDialog(this, catalog.Rows, _ws?.Il2Cpp, Open, query).Show();
    }
}
