using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class UnityAssetTablesTests
{
    [Theory]
    [InlineData(1, "GameObject")]
    [InlineData(4, "Transform")]
    [InlineData(20, "Camera")]
    [InlineData(21, "Material")]
    [InlineData(28, "Texture2D")]
    [InlineData(48, "Shader")]
    [InlineData(64, "MeshCollider")]
    [InlineData(74, "AnimationClip")]
    [InlineData(111, "Animation")]
    [InlineData(114, "MonoBehaviour")]
    [InlineData(213, "Sprite")]
    [InlineData(224, "RectTransform")]
    [InlineData(329, "VideoClip")]
    [InlineData(1001, "PrefabInstance")]
    [InlineData(1006, "TextureImporter")]
    [InlineData(687078895, "SpriteAtlas")]
    public void NamesMatchUnityClassIds(int classId, string expected) =>
        Assert.Equal(expected, UnityAssetTables.ClassName(classId));

    [Theory]
    [InlineData(99999)]
    [InlineData(-1)]
    [InlineData(100000)]
    public void UnknownIdsKeepTheNumber(int classId) =>
        Assert.Equal($"class {classId}", UnityAssetTables.ClassName(classId));
}
