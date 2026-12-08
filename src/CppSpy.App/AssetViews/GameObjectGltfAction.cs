using System.IO;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class GameObjectGltfAction : IAssetAction
{
    public string Header => "Export object tree as glTF (.glb)...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => rows.Count == 1 && rows[0].TypeName == "GameObject";

    public async Task RunAsync(AssetActionContext context)
    {
        var row = context.Rows[0];
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export object tree as glTF",
            Filter = "glTF binary (*.glb)|*.glb|All files (*.*)|*.*",
            FileName = AssetExporter.FileNameFor(row, new HashSet<string>(StringComparer.OrdinalIgnoreCase), ".glb"),
        };
        if (dialog.ShowDialog(context.Owner) != true) return;
        string path = dialog.FileName;
        context.Status("exporting object tree...");
        var catalog = context.Catalog;
        var glb = await Task.Run(() => Build(catalog, row));
        if (!glb.IsOk)
        {
            context.Status($"failed to export object tree: {glb.Error}");
            return;
        }
        var written = await Task.Run(() => WriteFile(path, glb.Value!.Bytes));
        if (!written.IsOk)
        {
            context.Status(written.Error!);
            return;
        }
        string skipped = glb.Value!.SkippedMeshes == 0 ? string.Empty : $", {glb.Value.SkippedMeshes} mesh(es) skipped";
        context.Status($"exported object tree to {PathDisplay.Mask(path)}{skipped}");
    }

    private static Result<Export> Build(AssetCatalog catalog, AssetRow row)
    {
        var tree = GltfTreeBuilder.Build(catalog, row);
        if (!tree.IsOk) return Result<Export>.Fail(tree.Error!);
        var bytes = GlbWriter.Write(tree.Value!.Scene);
        return bytes.IsOk ? Result<Export>.Ok(new Export(bytes.Value!, tree.Value.SkippedMeshes)) : Result<Export>.Fail(bytes.Error!);
    }

    private static Result<bool> WriteFile(string path, byte[] bytes)
    {
        try
        {
            File.WriteAllBytes(path, bytes);
            return Result<bool>.Ok(true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Fail($"failed to export object tree: {exception.Message}");
        }
    }

    private sealed record Export(byte[] Bytes, int SkippedMeshes);
}
