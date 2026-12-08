using System.Buffers.Binary;
using System.Numerics;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class GltfValidatorTests
{
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 1, 2, 3, 4];

    private static GltfScene Scene(bool skinned)
    {
        var positions = new float[] { 1, 0, 0, 2, 0, 0, 1, 1, 0 };
        var primitive = new GltfScene.Primitive(
            positions,
            [0, 0, 1, 0, 0, 1, 0, 0, 1],
            [0, 0, 1, 0, 0, 1],
            [0u, 1, 2],
            0,
            skinned ? new ushort[] { 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0 } : null,
            skinned ? new float[] { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 } : null);
        var identity = new float[16 * 1];
        identity[0] = identity[5] = identity[10] = identity[15] = 1;
        return new GltfScene(
            skinned
                ? [new GltfScene.Node("root", new Vector3(3, 4, 5), new Quaternion(0.5f, 0.5f, 0.5f, 0.5f), Vector3.One, 0, [1], 0),
                   new GltfScene.Node("bone", Vector3.Zero, Quaternion.Identity, Vector3.One, null, [])]
                : [new GltfScene.Node("root", new Vector3(3, 4, 5), new Quaternion(0.5f, 0.5f, 0.5f, 0.5f), Vector3.One, 0, [])],
            [0],
            [new GltfScene.Mesh("tri", [primitive])],
            [new GltfScene.Material("mat", Vector4.One, new GltfScene.TextureRef(0, new Vector2(2, 3), new Vector2(0.25f, -2.5f)), 0, 1,
                Vector3.Zero, null, null, "MASK", 0.5f, true)],
            [new GltfScene.Image("img", Png)],
            skinned ? [new GltfScene.Skin([1], 1, identity)] : []);
    }

    private static byte[] Valid(bool skinned = false) => GlbWriter.Write(Scene(skinned)).Value!;

    [Fact]
    public void ValidOutputHasNoRuleViolations()
    {
        Assert.Empty(GltfValidator.Check(Valid()));
    }

    [Fact]
    public void ValidSkinnedOutputHasNoRuleViolations()
    {
        Assert.Empty(GltfValidator.Check(Valid(skinned: true)));
    }

    [Fact]
    public void HeaderLengthMustMatchTheFile()
    {
        var glb = Valid();
        BinaryPrimitives.WriteUInt32LittleEndian(glb.AsSpan(8), (uint)glb.Length + 4);

        Assert.Contains("header length does not match the file length", GltfValidator.Check(glb));
    }

    [Fact]
    public void PositionDataThatDoesNotMatchTheBoundsIsReported()
    {
        var glb = Valid();
        int binStart = 20 + (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
        BitConverter.TryWriteBytes(glb.AsSpan(binStart + 8 + 8), 100f);

        var errors = GltfValidator.Check(glb);
        Assert.True(errors.Any(error => error.Contains("min or max does not match")), string.Join(" | ", errors));
    }

    [Fact]
    public void ImageThatIsNotPngIsReported()
    {
        var glb = GlbWriter.Write(Scene(false) with { Images = [new GltfScene.Image("img", [1, 2, 3, 4, 5, 6, 7, 8])] }).Value!;

        Assert.Contains("image bytes are not a png", GltfValidator.Check(glb));
    }

    [Fact]
    public void UnlistedTextureTransformIsReported()
    {
        var glb = Valid();
        int jsonLength = (int)BinaryPrimitives.ReadUInt32LittleEndian(glb.AsSpan(12));
        string json = System.Text.Encoding.ASCII.GetString(glb, 20, jsonLength);
        string broken = json.Replace("\"extensionsUsed\":[\"KHR_texture_transform\"],", string.Empty);
        broken = broken.PadRight(broken.Length + (4 - broken.Length % 4) % 4, ' ');
        var rebuilt = new List<byte>();
        rebuilt.AddRange(glb[..12]);
        rebuilt.AddRange(BitConverter.GetBytes((uint)broken.Length));
        rebuilt.AddRange(BitConverter.GetBytes(0x4E4F534Au));
        rebuilt.AddRange(System.Text.Encoding.ASCII.GetBytes(broken));
        rebuilt.AddRange(glb[(20 + jsonLength)..]);
        var bytes = rebuilt.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), (uint)bytes.Length);

        Assert.Contains("KHR_texture_transform is used but not listed in extensionsUsed", GltfValidator.Check(bytes));
    }
}
