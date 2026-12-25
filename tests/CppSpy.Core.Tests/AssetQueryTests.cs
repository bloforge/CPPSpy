using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class AssetQueryTests
{
    private static AssetRow Row(string file, string name, string typeName, long pathId = 1) =>
        new(file, null!, new SerializedObject(pathId, 0, 0, 0), typeName, name);

    [Theory]
    [InlineData("Texture2D", "pictures")]
    [InlineData("Sprite", "pictures")]
    [InlineData("CubemapArray", "pictures")]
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

    [Fact]
    public void QueryFiltersByFileAndSizeRange()
    {
        var rows = new[]
        {
            new AssetRow("a.assets", null!, new SerializedObject(1, 0, 0, 100), "Mesh", "small"),
            new AssetRow("b.assets", null!, new SerializedObject(2, 0, 0, 2000), "Mesh", "medium"),
            new AssetRow("b.assets", null!, new SerializedObject(3, 0, 0, 5000), "Mesh", "large"),
        };

        Assert.Equal(2, new AssetQuery(string.Empty, AssetCategory.All, null, "b.assets").Apply(rows).Count);
        Assert.Equal("medium", new AssetQuery(string.Empty, AssetCategory.All, null, null, 1000, 4000).Apply(rows).Single().Name);
        Assert.Equal(2, new AssetQuery(string.Empty, AssetCategory.All, null, null, 1000).Apply(rows).Count);
    }

    [Theory]
    [InlineData("2", 0, 2048)]
    [InlineData(" 3 ", 0, 3072)]
    [InlineData("", 7, 7)]
    [InlineData("-1", 7, 7)]
    [InlineData("12x", 7, 7)]
    public void KilobyteBoxesParseToBytes(string text, long fallback, long expected) =>
        Assert.Equal(expected, AssetQuery.ParseKilobytes(text, fallback));

    [Fact]
    public void ShortNameKeepsTheStartAndTheEnd()
    {
        Assert.Equal("abcd...nop", AssetQuery.ShortName("abcdefghijklmnop", 10));
        Assert.Equal("short", AssetQuery.ShortName("short", 10));
        Assert.Equal("abcdefgh", AssetQuery.ShortName("abcdefgh", 4));
        Assert.Equal(10, AssetQuery.ShortName("abcdefghijklmnop", 10).Length);
    }
}
