using System.IO;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TagManagerReaderTests
{
    private static byte[] Bytes(params byte[][] parts)
    {
        using var stream = new MemoryStream();
        foreach (var part in parts) stream.Write(part);
        return stream.ToArray();
    }

    private static byte[] Int(int value) => BitConverter.GetBytes(value);

    private static byte[] Str(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        var padded = new byte[(bytes.Length + 3) & ~3];
        bytes.CopyTo(padded, 0);
        return Bytes(Int(bytes.Length), padded);
    }

    private static byte[] Strings(params string[] values) =>
        Bytes([Int(values.Length), .. values.Select(Str)]);

    private static byte[] Tags(bool rendering) =>
        Bytes(
            Strings("Enemy", "Player"),
            Strings("Default", string.Empty, "UI"),
            Bytes(Int(1), Str("Default"), Int(0)),
            rendering ? Strings("Default", "Light Layer 1") : []);

    [Fact]
    public void ReadsTagsLayersAndSortingLayers()
    {
        var read = TagManagerReader.ParseFields(Tags(false), (2021, 3), false);

        Assert.True(read.IsOk, read.Error);
        var manager = read.Value!;
        Assert.Equal(["Enemy", "Player"], manager.Tags);
        Assert.Equal(["Default", string.Empty, "UI"], manager.Layers);
        Assert.Equal(["Default"], manager.SortingLayers);
        Assert.Empty(manager.RenderingLayers);
    }

    [Fact]
    public void ReadsRenderingLayersFromUnity6()
    {
        var read = TagManagerReader.ParseFields(Tags(true), (6000, 0), false);

        Assert.True(read.IsOk, read.Error);
        Assert.Equal(["Default", "Light Layer 1"], read.Value!.RenderingLayers);
    }

    [Fact]
    public void RejectsRenderingLayersOnOlderVersions()
    {
        var read = TagManagerReader.ParseFields(Tags(true), (2021, 3), false);

        Assert.False(read.IsOk);
    }

    [Fact]
    public void RejectsALayerCountThatRunsPastTheObject()
    {
        var read = TagManagerReader.ParseFields(Int(int.MaxValue), (2021, 3), false);

        Assert.False(read.IsOk);
    }
}
