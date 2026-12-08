namespace CppSpy.App.AssetViews;

public static class AssetViewRegistry
{
    public static readonly IReadOnlyList<IAssetViewer> Viewers =
    [
        new TextureViewer(),
        new MeshViewer(),
        new SoundViewer(),
        new VideoViewer(),
    ];

    public static readonly IReadOnlyList<IAssetAction> Actions =
    [
        new SaveVideoAction(),
    ];
}
