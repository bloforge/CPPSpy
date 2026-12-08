using CppSpy.App.Views;
using CppSpy.Core.Assets;

namespace CppSpy.App;

public partial class MainWindow
{
    private async Task StringsInAssetsAsync()
    {
        if (_ws is null) return;
        var workspace = _ws;
        if (await LoadAssetsAsync() is not { } loaded || workspace != _ws) return;
        var rows = loaded.Catalog.Rows;
        var program = workspace.Il2Cpp;
        SetBusy(true, "reading strings from assets...");
        var result = await Task.Run(() => AssetTexts.Collect(rows, program, AssetTexts.DefaultLimit, null, CancellationToken.None));
        if (workspace != _ws) return;
        SetBusy(false, $"read {result.Texts.Count:N0} string(s) from {loaded.Title}");
        OpenDoc($"assets-strings:{loaded.Title}", () =>
        {
            var view = new StringsInAssetsView(result.Texts, result.LimitReached);
            return (view, $"Strings in Assets ({result.Texts.Count:N0})");
        }, preview: false);
    }
}
