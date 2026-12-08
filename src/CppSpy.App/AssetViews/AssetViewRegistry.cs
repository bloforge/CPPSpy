namespace CppSpy.App.AssetViews;

public static class AssetViewRegistry
{
    public static readonly IReadOnlyList<IAssetViewer> Viewers =
    [
        new TextureViewer(),
    ];

    public static readonly IReadOnlyList<IAssetAction> Actions =
    [
    ];
}
