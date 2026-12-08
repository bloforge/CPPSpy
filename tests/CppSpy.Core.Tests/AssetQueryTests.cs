using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class AssetQueryTests
{
    private static AssetRow Row(string file, string name, string typeName, long pathId = 1) =>
        new(file, null!, new SerializedObject(pathId, 0, 0, 0), typeName, name);

    [Theory]
    [InlineData("Texture2D", "pictures")]
    [InlineData("Sprite", "pictures")]
    [InlineData("AudioClip", "sounds")]
    [InlineData("Mesh", "models")]
    [InlineData("TextAsset", "text")]
    [InlineData("MonoScript", "scripts")]
    [InlineData("MonoBehaviour", "scripts")]
    [InlineData("Transform", "scenes")]
    [InlineData("GameObject", "scenes")]
    [InlineData("Font", "other")]
    [InlineData("Animator", "other")]
    public void TypesFallIntoTheirCategory(string typeName, string category) =>
        Assert.Equal(category, AssetCategory.Of(typeName));

    [Fact]
    public void CountsAddUpPerCategoryAndInAll()
    {
        var rows = new[]
        {
            Row("a", "x", "Texture2D"), Row("a", "y", "Texture2D"), Row("a", "z", "Transform"),
            Row("a", "w", "Font"),
        };

        var counts = AssetCategory.Counts(rows);

        Assert.Equal(2, counts["pictures"]);
        Assert.Equal(0, counts["sounds"]);
        Assert.Equal(1, counts["scenes"]);
        Assert.Equal(1, counts["other"]);
        Assert.Equal(4, counts[AssetCategory.All]);
    }

    [Fact]
    public void InitialCategoryIsTheFirstNonEmptyOne()
    {
        var withSounds = AssetCategory.Counts([Row("a", "x", "AudioClip"), Row("a", "y", "Transform")]);
        var empty = AssetCategory.Counts([]);

        Assert.Equal("sounds", AssetCategory.Initial(withSounds));
        Assert.Equal(AssetCategory.All, AssetCategory.Initial(empty));
    }

    [Fact]
    public void QueryKeepsOnlyTheChosenCategory()
    {
        var rows = new[] { Row("a", "hero", "Texture2D"), Row("a", "hero", "Transform"), Row("a", "hero", "Mesh") };

        var pictures = new AssetQuery(string.Empty, "pictures", null).Apply(rows);
        var everything = new AssetQuery(string.Empty, AssetCategory.All, null).Apply(rows);

        Assert.Single(pictures);
        Assert.Equal("Texture2D", pictures[0].TypeName);
        Assert.Equal(3, everything.Count);
    }

    [Fact]
    public void QueryMatchesNameTypeScriptAndFileIgnoringCase()
    {
        var rows = new[] { Row("level0.assets", "Knight", "Texture2D"), Row("level1.assets", "Orc", "Mesh") };

        Assert.Single(new AssetQuery("KNIGHT", AssetCategory.All, null).Apply(rows));
        Assert.Single(new AssetQuery("mesh", AssetCategory.All, null).Apply(rows));
        Assert.Single(new AssetQuery("level1", AssetCategory.All, null).Apply(rows));
        Assert.Empty(new AssetQuery("dragon", AssetCategory.All, null).Apply(rows));
    }

    [Fact]
    public void QueryAlsoRespectsTheTypeChoice()
    {
        var rows = new[] { Row("a", "x", "Texture2D"), Row("a", "y", "Sprite") };

        var shown = new AssetQuery(string.Empty, "pictures", "Sprite").Apply(rows);

        Assert.Single(shown);
        Assert.Equal("y", shown[0].Name);
    }
}
