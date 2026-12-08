using System.IO;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class MeshGltfAction : IAssetAction
{
    public string Header => "Export as glTF (.glb)...";

    public bool CanRun(IReadOnlyList<AssetRow> rows) => rows.Count == 1 && rows[0].TypeName == "Mesh";

    public async Task RunAsync(AssetActionContext context)
    {
        var row = context.Rows[0];
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Export mesh as glTF",
            Filter = "glTF binary (*.glb)|*.glb|All files (*.*)|*.*",
            FileName = AssetExporter.FileNameFor(row, new HashSet<string>(StringComparer.OrdinalIgnoreCase), ".glb"),
        };
        if (dialog.ShowDialog(context.Owner) != true) return;
        string path = dialog.FileName;
        var streams = context.Catalog.Streams;
        context.Status("exporting mesh...");
        var glb = await Task.Run(() => Build(row, streams));
        if (!glb.IsOk)
        {
            context.Status($"failed to export mesh: {glb.Error}");
            return;
        }
        var written = await Task.Run(() => WriteFile(path, glb.Value!));
        context.Status(written.IsOk ? $"exported mesh to {PathDisplay.Mask(path)}" : written.Error!);
    }

    private static Result<byte[]> Build(AssetRow row, IReadOnlyDictionary<string, StreamSource> streams)
    {
        var mesh = MeshReader.Read(row.Serialized, row.Object, streams);
        return mesh.IsOk ? GlbWriter.Write(GltfSceneBuilder.ForMesh(mesh.Value!)) : Result<byte[]>.Fail(mesh.Error!);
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
            return Result<bool>.Fail($"failed to export mesh: {exception.Message}");
        }
    }
}
