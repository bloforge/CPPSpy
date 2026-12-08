using System.IO;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class GltfSceneAction : IAssetAction
{
    public string Header => "Export whole scene as glTF (.glb)...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => rows.Count == 1;

    public async Task RunAsync(AssetActionContext context)
    {
        var row = context.Rows[0];
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export scene as glTF",
            Filter = "glTF binary (*.glb)|*.glb|All files (*.*)|*.*",
            FileName = $"{Path.GetFileName(row.File)}.glb",
        };
        if (dialog.ShowDialog(context.Owner) != true) return;
        var file = row.Serialized;
        string fileName = row.File;
        context.Status("reading scene roots...");
        var roots = await Task.Run(() => GltfSceneRoots.Of(file, fileName));
        if (roots.Count == 0)
        {
            context.Status("this file has no root objects to export");
            return;
        }
        await GltfExportRun.RunAsync(context, roots, dialog.FileName, null, GltfExportRun.SceneTextureSide, GltfExportRun.SceneMaxNodes);
    }
}
