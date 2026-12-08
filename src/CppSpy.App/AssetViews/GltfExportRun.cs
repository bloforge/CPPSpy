using System.IO;
using CppSpy.App.Dialogs;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public static class GltfExportRun
{
    public const int SceneTextureSide = 1024;
    public const int SceneMaxNodes = 200000;
    public const int SelectionTextureSide = GltfTreeBuilder.DefaultTextureSide;
    public const int SelectionMaxNodes = GltfTreeBuilder.DefaultMaxNodes;

    private sealed record Encoded(byte[] Bytes, int SkippedMeshes);

    public static async Task RunAsync(AssetActionContext context, IReadOnlyList<AssetRow> roots, string? file, string? folder, int textureSide, int maxNodes)
    {
        var dialog = new ExportProgressDialog { Owner = context.Owner };
        var progress = new Progress<string>(dialog.SetStatus);
        dialog.Show();
        var token = dialog.Cancellation.Token;
        try
        {
            if (file is not null) await WriteOne(context, roots, file, textureSide, maxNodes, progress, token);
            else if (folder is not null) await WriteEach(context, roots, folder, textureSide, maxNodes, progress, token);
        }
        catch (OperationCanceledException)
        {
            context.Status("glTF export cancelled");
        }
        finally
        {
            dialog.Close();
        }
    }

    private static async Task WriteOne(AssetActionContext context, IReadOnlyList<AssetRow> roots, string path, int textureSide, int maxNodes,
        IProgress<string> progress, CancellationToken token)
    {
        context.Status("exporting glTF...");
        var encoded = await Task.Run(() => Encode(context.Catalog, roots, textureSide, maxNodes, token, progress), token);
        if (!encoded.IsOk)
        {
            context.Status($"failed to export glTF: {encoded.Error}");
            return;
        }
        var written = await Task.Run(() => WriteFile(path, encoded.Value!.Bytes), token);
        if (!written.IsOk)
        {
            context.Status(written.Error!);
            return;
        }
        string skipped = encoded.Value!.SkippedMeshes == 0 ? string.Empty : $", {encoded.Value.SkippedMeshes} mesh(es) skipped";
        context.Status($"exported {roots.Count:N0} object(s) to {PathDisplay.Mask(path)}{skipped}");
    }

    private static async Task WriteEach(AssetActionContext context, IReadOnlyList<AssetRow> roots, string folder, int textureSide, int maxNodes,
        IProgress<string> progress, CancellationToken token)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int written = 0;
        var failed = new List<string>();
        for (int i = 0; i < roots.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var root = roots[i];
            string name = AssetExporter.FileNameFor(root, used, ".glb");
            progress.Report($"exporting {i + 1:N0} of {roots.Count:N0}: {name}");
            var encoded = await Task.Run(() => Encode(context.Catalog, [root], textureSide, maxNodes, token, null), token);
            if (!encoded.IsOk)
            {
                failed.Add($"{name}: {encoded.Error}");
                continue;
            }
            var writeResult = await Task.Run(() => WriteFile(Path.Combine(folder, name), encoded.Value!.Bytes), token);
            if (writeResult.IsOk) written++;
            else failed.Add($"{name}: {writeResult.Error}");
        }
        string tail = failed.Count == 0 ? string.Empty : $", {failed.Count:N0} failed";
        context.Status($"exported {written:N0} of {roots.Count:N0} glTF file(s) to {PathDisplay.Mask(folder)}{tail}");
    }

    private static Result<Encoded> Encode(AssetCatalog catalog, IReadOnlyList<AssetRow> roots, int textureSide, int maxNodes, CancellationToken token, IProgress<string>? progress)
    {
        var built = GltfTreeBuilder.Build(catalog, roots, textureSide, token, progress, maxNodes);
        if (!built.IsOk) return Result<Encoded>.Fail(built.Error!);
        var glb = GlbWriter.Write(built.Value!.Scene);
        return glb.IsOk ? Result<Encoded>.Ok(new Encoded(glb.Value!, built.Value.SkippedMeshes)) : Result<Encoded>.Fail(glb.Error!);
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
            return Result<bool>.Fail($"cannot write {PathDisplay.Mask(path)}: {exception.Message}");
        }
    }
}
