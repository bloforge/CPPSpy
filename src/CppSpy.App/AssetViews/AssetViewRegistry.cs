namespace CppSpy.App.AssetViews;

public static class AssetViewRegistry
{
    public static readonly IReadOnlyList<IAssetViewer> Viewers =
    [
        new TextureViewer(),
        new MeshViewer(),
        new PrefabViewer(),
        new SoundViewer(),
        new VideoViewer(),
        new MaterialViewer(),
        new AnimationClipViewer(),
        new AnimatorControllerViewer(),
        new PhysicMaterialViewer(),
        new TagManagerViewer(),
        new SpriteViewer(),
    ];

    public static readonly IReadOnlyList<IAssetAction> Actions =
    [
        new SaveVideoAction(),
        new SaveSoundsAction(".wav"),
        new SaveSoundsAction(".ogg"),
        new FindMaterialsAction(),
        new SpriteExportAction(),
        new ReplaceTextureAction(),
        new ReplaceSoundAction(),
        new MeshGltfAction(),
        new SaveAsNewApkAction(),
        new SaveEditedBundleAction(),
        new PictureExportAction(),
        new GltfSceneAction(),
        new GltfSelectionAction(false),
        new GltfSelectionAction(true),
    ];
}
