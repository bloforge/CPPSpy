using System.Windows;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class PrefabViewer : IAssetViewer
{
    public bool CanShow(AssetRow row) => row.TypeName == "GameObject";

    public async Task<Result<FrameworkElement>> CreateAsync(AssetViewContext context)
    {
        var row = context.Row;
        var catalog = context.Catalog;
        var index = await RendererIndexCache.For(catalog);
        var parts = await Task.Run(() => PrefabHierarchy.Collect(index, row));
        if (parts.Count == 0) return Result<FrameworkElement>.Fail("no meshes under this object");
        var scene = await Task.Run(() => PrefabModel.Build(parts, catalog, index));
        return scene.IsOk
            ? Result<FrameworkElement>.Ok(new MeshViewport(scene.Value!, null, catalog, index, []))
            : Result<FrameworkElement>.Fail(scene.Error!);
    }
}
