using System.Windows;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.App.AssetViews;

public sealed record AssetActionContext(Window Owner, IReadOnlyList<AssetRow> Rows, AssetCatalog Catalog, Il2CppProgram? Program, AssetEditSession Edits, Action<string> Status, Action Refresh, string? ArchivePath, IReadOnlySet<string> LoadedPaths);
