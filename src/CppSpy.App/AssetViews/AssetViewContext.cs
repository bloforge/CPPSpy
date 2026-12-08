using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App.AssetViews;

public sealed record AssetViewContext(AssetRow Row, AssetCatalog Catalog, Il2CppProgram? Program, Action<AssetRow> Select, Func<IReadOnlyList<AssetRow>>? Shown = null);
