using CppSpy.App.Views;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;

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
            var view = new StringsInAssetsView(result.Texts, result.LimitReached, text => _ = ShowStringInCodeAsync(text));
            return (view, $"Strings in Assets ({result.Texts.Count:N0})");
        }, preview: false);
    }

    private async Task ShowStringInCodeAsync(string text)
    {
        if (_ws?.Il2Cpp is not { } program) return;
        var workspace = _ws;
        int index = await Task.Run(() => FindStringLiteral(program, text));
        if (workspace != _ws) return;
        if (index < 0)
        {
            StatusState.Text = "no code loads this exact string";
            return;
        }
        await GoToStringUseAsync(index);
    }

    private static int FindStringLiteral(Il2CppProgram program, string text)
    {
        int count = program.Meta.StringLiterals.Length;
        for (int i = 0; i < count; i++)
            if (string.Equals(program.Meta.GetStringLiteral(i), text, StringComparison.Ordinal)) return i;
        return -1;
    }
}
