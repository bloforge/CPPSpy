using System.Runtime.CompilerServices;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public static class RendererIndexCache
{
    private static readonly ConditionalWeakTable<AssetCatalog, Task<RendererIndex>> Indexes = new();

    public static Task<RendererIndex> For(AssetCatalog catalog) => Indexes.GetValue(catalog, owner => Task.Run(() => RendererIndex.Build(owner)));
}
