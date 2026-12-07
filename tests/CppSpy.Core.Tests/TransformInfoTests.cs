using System.Numerics;
using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class TransformInfoTests
{
    private const string LittleEndianHex =
        "00000000 05000000 00000000" +
        " 00000000 00000000 00000000 0000803F" +
        " 0000C03F 00000000 000000C0" +
        " 0000803F 0000803F 0000803F" +
        " 01000000" +
        " 00000000 09000000 00000000" +
        " 00000000 00000000 00000000";

    private const string BigEndianHex =
        "00000000 00000000 00000005" +
        " 00000000 00000000 00000000 3F800000" +
        " 3FC00000 00000000 C0000000" +
        " 3F800000 3F800000 3F800000" +
        " 00000001" +
        " 00000000 00000000 00000009" +
        " 00000000 00000000 00000000";

    [Fact]
    public void ReadsLittleEndianLayout()
    {
        var result = TransformInfo.Read(Hex(LittleEndianHex), bigEndian: false);

        Assert.True(result.IsOk);
        var info = result.Value!;
        Assert.Equal(new ObjectPointer(0, 5), info.GameObject);
        Assert.Equal(new Quaternion(0, 0, 0, 1), info.LocalRotation);
        Assert.Equal(new Vector3(1.5f, 0, -2), info.LocalPosition);
        Assert.Equal(new Vector3(1, 1, 1), info.LocalScale);
        Assert.Equal(new[] { new ObjectPointer(0, 9) }, info.Children);
        Assert.Equal(new ObjectPointer(0, 0), info.Father);
        Assert.False(info.Father.IsLocal);
    }

    [Fact]
    public void ReadsBigEndianLayout()
    {
        var result = TransformInfo.Read(Hex(BigEndianHex), bigEndian: true);

        Assert.True(result.IsOk);
        var info = result.Value!;
        Assert.Equal(new ObjectPointer(0, 5), info.GameObject);
        Assert.Equal(new Quaternion(0, 0, 0, 1), info.LocalRotation);
        Assert.Equal(new Vector3(1.5f, 0, -2), info.LocalPosition);
        Assert.Equal(new[] { new ObjectPointer(0, 9) }, info.Children);
    }

    [Fact]
    public void TruncatedTransformFailsWithoutThrowing()
    {
        var result = TransformInfo.Read(Hex(LittleEndianHex)[..40], bigEndian: false);

        Assert.False(result.IsOk);
        Assert.NotNull(result.Error);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0x10000000)]
    public void ChildCountOutOfRangeFails(int count)
    {
        var bytes = new Writer().Zeros(52).I32(count).Zeros(24).ToArray();

        Assert.False(TransformInfo.Read(bytes, bigEndian: false).IsOk);
    }

    [Fact]
    public void PreviewNamesTransformsAndTheirParents()
    {
        var player = new Writer().I32(1).I32(0).I64(2).I32(0).Prefixed("Player").ToArray();
        var child = new Writer().I32(1).I32(0).I64(3).I32(0).Prefixed("Child").ToArray();
        var root = Transform(gameObject: 1, position: [1.5f, 0, -2], children: [3], father: 0);
        var leaf = Transform(gameObject: 4, position: [0, 0, 0], children: [], father: 2);
        byte[] file = BuildSerialized(17, [(4, false), (1, false)],
        [
            (1, 1, player),
            (2, 0, root),
            (3, 0, leaf),
            (4, 1, child),
        ]);
        var serialized = SerializedFile.Open(file).Value!;

        string rootText = AssetPreview.Describe(new AssetRow("test.assets", serialized, serialized.Objects.Single(o => o.PathId == 2), "Transform", string.Empty));
        string leafText = AssetPreview.Describe(new AssetRow("test.assets", serialized, serialized.Objects.Single(o => o.PathId == 3), "Transform", string.Empty));

        Assert.Equal(
            "game object: Player\nlocal position: 1.5, 0, -2\nlocal rotation: 0, 0, 0, 1\nlocal scale: 1, 1, 1\nparent: none (root)\nchildren: 1\n  Child",
            rootText);
        Assert.Equal(
            "game object: Child\nlocal position: 0, 0, 0\nlocal rotation: 0, 0, 0, 1\nlocal scale: 1, 1, 1\nparent: Player\nchildren: 0",
            leafText);
    }

    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", string.Empty));

    private static byte[] Transform(long gameObject, float[] position, long[] children, long father)
    {
        var writer = new Writer().I32(0).I64(gameObject);
        foreach (float value in new float[] { 0, 0, 0, 1 }) writer.I32(BitConverter.SingleToInt32Bits(value));
        foreach (float value in position) writer.I32(BitConverter.SingleToInt32Bits(value));
        foreach (float value in new float[] { 1, 1, 1 }) writer.I32(BitConverter.SingleToInt32Bits(value));
        writer.I32(children.Length);
        foreach (long child in children) writer.I32(0).I64(child);
        return writer.I32(0).I64(father).ToArray();
    }
}
