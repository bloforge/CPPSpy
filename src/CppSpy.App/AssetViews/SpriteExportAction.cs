using System.IO;
using CppSpy.Core;
using CppSpy.Core.Assets;
using Microsoft.Win32;

namespace CppSpy.App.AssetViews;

public sealed class SpriteExportAction : IAssetAction
{
    public string Header => "Export sprite as PNG...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => rows.Count == 1 && rows[0].TypeName == "Sprite";

    public async Task RunAsync(AssetActionContext context)
    {
        var row = context.Rows[0];
        var dialog = new SaveFileDialog
        {
            Title = "Export sprite",
            Filter = "PNG image (*.png)|*.png|All files (*.*)|*.*",
            FileName = SafeFileName(row.Name) + ".png",
        };
        if (dialog.ShowDialog(context.Owner) != true) return;
        string name = Path.GetFileName(dialog.FileName);
        context.Status($"exporting {name}...");
        var png = await Task.Run(() => SpriteImage.Png(context.Catalog, row));
        if (!png.IsOk)
        {
            context.Status($"failed to export {name}: {png.Error}");
            return;
        }
        try
        {
            await File.WriteAllBytesAsync(dialog.FileName, png.Value!);
            context.Status($"exported {name}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            context.Status($"failed to export {name}: {exception.Message}");
        }
    }

    private static string SafeFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(name.Select(character => invalid.Contains(character) ? '_' : character).ToArray()).Trim();
        return cleaned.Length == 0 ? "sprite" : cleaned;
    }
}
