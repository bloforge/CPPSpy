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
        if (!scene.IsOk) return Result<FrameworkElement>.Fail(scene.Error!);
        var index = await RendererIndexCache.For(context.Catalog);
        return Result<FrameworkElement>.Ok(new MeshViewport(scene.Value!, mesh.Value!, context.Catalog, index, index.UsesOf(row)));
    }
}
