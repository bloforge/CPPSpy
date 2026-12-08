using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class GltfSelectionAction(bool separate) : IAssetAction
{
    public string Header => separate ? "Export selected objects as separate glTF files..." : "Export selected objects as one glTF (.glb)...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => rows.Any(row => row.TypeName == "GameObject");

    public async Task RunAsync(AssetActionContext context)
    {
        var roots = context.Rows.Where(row => row.TypeName == "GameObject").ToList();
        if (roots.Count == 0) return;
        if (separate)
        {
            var folder = new Microsoft.Win32.OpenFolderDialog { Title = "Choose a folder for the glTF files" };
            if (folder.ShowDialog(context.Owner) != true) return;
            await GltfExportRun.RunAsync(context, roots, null, folder.FolderName, GltfExportRun.SelectionTextureSide, GltfExportRun.SelectionMaxNodes);
            return;
        }
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export selected objects as glTF",
            Filter = "glTF binary (*.glb)|*.glb|All files (*.*)|*.*",
            FileName = roots.Count == 1 ? AssetExporter.FileNameFor(roots[0], new HashSet<string>(StringComparer.OrdinalIgnoreCase), ".glb") : "selection.glb",
        };
        if (dialog.ShowDialog(context.Owner) != true) return;
        await GltfExportRun.RunAsync(context, roots, dialog.FileName, null, GltfExportRun.SelectionTextureSide, GltfExportRun.SelectionMaxNodes);
    }
}
