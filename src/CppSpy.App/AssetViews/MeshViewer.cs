using System.Windows;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class MeshViewer : IAssetViewer
{
    public bool CanShow(AssetRow row) => row.TypeName == "Mesh";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var row = context.Row;
        var streams = context.Catalog.Streams;
        var mesh = await Task.Run(() => MeshReader.Read(row.Serialized, row.Object, streams));
        if (!mesh.IsOk) return Result<FrameworkElement>.Fail(mesh.Error!);
        int triangles = mesh.Value!.Triangles.Count / 3;
        if (triangles > MeshModel.MaxTriangles) return Result<FrameworkElement>.Fail($"mesh has {triangles} triangles, the viewer shows up to {MeshModel.MaxTriangles}");
        var scene = await Task.Run(() => MeshModel.Build(mesh.Value!));
        return scene.IsOk
            ? Result<FrameworkElement>.Ok(new MeshViewport(scene.Value!))
            : Result<FrameworkElement>.Fail(scene.Error!);
    }
}
