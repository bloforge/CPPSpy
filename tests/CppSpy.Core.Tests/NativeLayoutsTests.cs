using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class NativeLayoutsTests
{
    [Theory]
    [InlineData("2019.4.41f2", 0)]
    [InlineData("2020.3.1f1", 0)]
    [InlineData("2021.3.45f2", 1)]
    [InlineData("2022.1.0f1", 1)]
    [InlineData("2022.2.0f1", 2)]
    [InlineData("2022.3.62f2", 2)]
    [InlineData("2023.2.1f1", 2)]
    [InlineData("6000.0.78f1", 3)]
    public void VersionMapsToItsLayoutEra(string version, int era)
    {
        Assert.Equal(era, NativeLayouts.Era(version));
    }

    [Theory]
    [InlineData("2019.3.0f1")]
    [InlineData("2018.4.36f1")]
    [InlineData("garbage")]
    public void VersionsBeforeTheCoveredRangeHaveNoLayout(string version)
    {
        Assert.Null(NativeLayouts.Era(version));
        Assert.Null(NativeLayouts.TreeFor(81, version));
    }

    [Fact]
    public void ParsesLevelTypeNameAndHexFlags()
    {
        var tree = NativeLayouts.Parse("0|AudioListener|Base|8000\n1|PPtr<GameObject>|m_GameObject|41\n2|int|m_FileID|41\n1|UInt8|m_Enabled|4101\n");

        Assert.Equal(4, tree.Nodes.Count);
        Assert.Equal(("PPtr<GameObject>", 1, 0x41), (tree.Nodes[1].Type, tree.Nodes[1].Level, tree.Nodes[1].MetaFlag));
        Assert.Equal(0x4101, tree.Nodes[3].MetaFlag);
    }

    [Fact]
    public void UnknownClassHasNoLayout()
    {
        Assert.False(NativeLayouts.Covers(999999));
        Assert.Null(NativeLayouts.TreeFor(999999, "2021.3.45f2"));
    }

    [Fact]
    public void DroppedEraHasNoLayout()
    {
        Assert.Null(NativeLayouts.TreeFor(129, "6000.0.78f1"));
        Assert.NotNull(NativeLayouts.TreeFor(129, "2022.3.62f2"));
    }

    [Fact]
    public void AudioListenerReadsItsGameObjectAndEnabledFlag()
    {
        var tree = NativeLayouts.TreeFor(81, "2021.3.45f2")!;
        byte[] data = [0, 0, 0, 0, 8, 7, 6, 5, 4, 3, 2, 1, 1, 0, 0, 0];

        var value = TreeValueReader.Read(tree, data, false).Value!;

        Assert.Empty(value.Notes!);
        var gameObject = value.Children!.Single(child => child.Name == "m_GameObject");
        Assert.Equal(0x0102030405060708L, ((Dictionary<string, object?>)gameObject.Value!)["pathId"]);
        Assert.Equal((byte)1, value.Children!.Single(child => child.Name == "m_Enabled").Value);
    }

    [Fact]
    public void AudioListenerWithExtraBytesReportsTheMismatch()
    {
        var tree = NativeLayouts.TreeFor(81, "2021.3.45f2")!;
        byte[] data = [0, 0, 0, 0, 8, 7, 6, 5, 4, 3, 2, 1, 1, 0, 0, 0, 9, 9, 9, 9];

        var value = TreeValueReader.Read(tree, data, false).Value!;

        Assert.Contains(value.Notes!, note => note.Contains("bytes left"));
    }

    [Fact]
    public void CanvasGroupAlignsBoolsAsFlagged()
    {
        var tree = NativeLayouts.TreeFor(225, "2021.3.45f2")!;
        byte[] data =
        [
            0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
            1, 0, 0, 0,
            0, 0, 128, 63,
            1, 0, 0, 0,
        ];

        var value = TreeValueReader.Read(tree, data, false).Value!;

        Assert.Empty(value.Notes!);
        Assert.Equal(1.0f, value.Children!.Single(child => child.Name == "m_Alpha").Value);
    }
}
