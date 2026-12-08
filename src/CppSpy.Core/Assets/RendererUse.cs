namespace CppSpy.Core.Assets;

public sealed record RendererUse(AssetRow Renderer, AssetRow? GameObject, IReadOnlyList<AssetRow?> Materials, bool Skinned, IReadOnlyList<AssetRow?> Bones, AssetRow? RootBone);
