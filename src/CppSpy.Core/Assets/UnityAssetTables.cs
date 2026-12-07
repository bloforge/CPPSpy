namespace CppSpy.Core.Assets;

internal static class UnityAssetTables
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [1] = "GameObject",
        [4] = "Transform",
        [21] = "Material",
        [23] = "MeshRenderer",
        [28] = "Texture2D",
        [33] = "MeshFilter",
        [43] = "Mesh",
        [49] = "TextAsset",
        [65] = "BoxCollider",
        [74] = "AnimationClip",
        [81] = "AudioListener",
        [82] = "AudioSource",
        [83] = "AudioClip",
        [89] = "Cubemap",
        [90] = "Avatar",
        [95] = "Animator",
        [108] = "Light",
        [111] = "Camera",
        [114] = "MonoBehaviour",
        [115] = "MonoScript",
        [128] = "Font",
        [135] = "SphereCollider",
        [136] = "CapsuleCollider",
        [137] = "SkinnedMeshRenderer",
        [198] = "ParticleSystem",
        [212] = "SpriteRenderer",
        [213] = "Sprite",
        [222] = "CanvasRenderer",
        [223] = "Canvas",
        [224] = "RectTransform",
        [225] = "CanvasGroup",
    };

    public static string ClassName(int classId) =>
        Names.TryGetValue(classId, out var name) ? name : $"class {classId}";
}
