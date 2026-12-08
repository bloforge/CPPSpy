using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class MeshReaderTests
{
    private static readonly float[] Positions = [2, 0, 0, 3, 0, 0, 2, 1, 0];
    private static readonly float[] Uvs = [0, 0, 1, 0, 0, 1];

    [Fact]
    public void ReadsUncompressedMeshFromTheInlineVertexData()
    {
        var bytes = MeshBytes(2019, 4);

        var result = MeshReader.ParseFields(bytes, false, (2019, 4), new Dictionary<string, StreamSource>());

        Assert.True(result.IsOk, result.Error);
        var mesh = result.Value!;
        Assert.Equal("Tri", mesh.Name);
        Assert.Equal(3, mesh.VertexCount);
        Assert.Equal(Positions, mesh.Vertices);
        Assert.Equal(Uvs, mesh.Uv);
        Assert.Null(mesh.Normals);
        Assert.Equal(new uint[] { 0, 1, 2 }, mesh.Triangles);
        Assert.Equal(0, mesh.SkippedSubMeshes);
    }

    [Fact]
    public void WritesLeftHandedPositionsAsObjWithFlippedWinding()
    {
        var mesh = MeshReader.ParseFields(MeshBytes(2019, 4), false, (2019, 4), new Dictionary<string, StreamSource>()).Value!;

        string obj = MeshObj.Write(mesh);

        Assert.Equal(
            "o Tri\n" +
            "v -2 0 0\n" +
            "v -3 0 0\n" +
            "v -2 1 0\n" +
            "vt 0 0\n" +
            "vt 1 0\n" +
            "vt 0 1\n" +
            "f 1/1 3/3 2/2\n",
            obj);
    }

    [Fact]
    public void Unity2018ReadsWithoutTheBoneBoundsFields()
    {
        var bytes = MeshBytes(2018, 2);

        var mesh = MeshReader.ParseFields(bytes, false, (2018, 2), new Dictionary<string, StreamSource>()).Value!;

        Assert.Equal(Positions, mesh.Vertices);
    }

    [Fact]
    public void ReadsVertexDataFromTheStreamWhenThePathIsSet()
    {
        var vertices = Floats(Positions[..3].Concat(Uvs[..2]).Concat(Positions[3..6]).Concat(Uvs[2..4]).Concat(Positions[6..9]).Concat(Uvs[4..6]).ToArray());
        var streams = new Dictionary<string, StreamSource>(StringComparer.OrdinalIgnoreCase) { ["CAB-9.resS"] = StreamSource.FromBytes("CAB-9.resS", [0xAA, 0xAA, .. vertices]) };
        var bytes = MeshBytes(2019, 4, path: "archive:/CAB-9/CAB-9.resS", streamOffset: 2, streamSize: vertices.Length, inlineVertices: false);

        var mesh = MeshReader.ParseFields(bytes, false, (2019, 4), streams);

        Assert.True(mesh.IsOk, mesh.Error);
        Assert.Equal(Positions, mesh.Value!.Vertices);
        Assert.Equal(Uvs, mesh.Value.Uv);
    }

    [Fact]
    public void ExtraComponentsOfAChannelAreDropped()
    {
        var mesh = MeshReader.ParseFields(MeshBytes(2019, 4, uvChannel: [0, 12, 2, 4]), false, (2019, 4), new Dictionary<string, StreamSource>());

        Assert.Equal(6, MeshUvLength(mesh));
    }

    [Fact]
    public void Unity2018FormatsAreOneHigher()
    {
        var mesh = MeshReader.ParseFields(MeshBytes(2018, 2, uvChannel: [0, 12, 5, 4]), false, (2018, 2), new Dictionary<string, StreamSource>());

        Assert.True(mesh.IsOk, mesh.Error);
        Assert.Equal(Positions, mesh.Value!.Vertices);
    }

    private static int MeshUvLength(Result<MeshReader.MeshData> mesh) => mesh.IsOk ? mesh.Value!.Uv!.Length : -1;

    [Fact]
    public void ReadsVertexColoursFromAUnorm8Channel()
    {
        byte[] channels = [0, 0, 0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 12, 2, 4, 0, 16, 0, 2];
        var rows = new List<byte>();
        byte[] colours = [255, 0, 0, 255, 0, 255, 0, 128, 0, 0, 255, 0];
        for (int v = 0; v < 3; v++)
        {
            rows.AddRange(Floats([Positions[v * 3], Positions[v * 3 + 1], Positions[v * 3 + 2]]));
            rows.AddRange(colours[(v * 4)..(v * 4 + 4)]);
            rows.AddRange(Floats([Uvs[v * 2], Uvs[v * 2 + 1]]));
        }
        var bytes = MeshBytes(2019, 4, channelTable: channels, vertexRows: rows.ToArray());

        var mesh = MeshReader.ParseFields(bytes, false, (2019, 4), new Dictionary<string, StreamSource>());

        Assert.True(mesh.IsOk, mesh.Error);
        Assert.Equal(Uvs, mesh.Value!.Uv);
        Assert.Equal(new float[] { 1, 0, 0, 1, 0, 1, 0, 128 / 255f, 0, 0, 1, 0 }, mesh.Value.Colors);
    }

    [Fact]
    public void ReadsTheSecondUvSet()
    {
        byte[] channels = [0, 0, 0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 12, 0, 2, 0, 20, 0, 2];
        var rows = new List<byte>();
        float[] uv1 = [0.5f, 0.5f, 0.25f, 0.75f, 1f, 1f];
        for (int v = 0; v < 3; v++)
        {
            rows.AddRange(Floats([Positions[v * 3], Positions[v * 3 + 1], Positions[v * 3 + 2]]));
            rows.AddRange(Floats([Uvs[v * 2], Uvs[v * 2 + 1]]));
            rows.AddRange(Floats([uv1[v * 2], uv1[v * 2 + 1]]));
        }
        var bytes = MeshBytes(2019, 4, channelTable: channels, vertexRows: rows.ToArray());

        var mesh = MeshReader.ParseFields(bytes, false, (2019, 4), new Dictionary<string, StreamSource>());

        Assert.True(mesh.IsOk, mesh.Error);
        Assert.Equal(Uvs, mesh.Value!.Uv);
        Assert.Equal(uv1, mesh.Value.Uv1);
        Assert.Null(mesh.Value.Colors);
    }

    [Fact]
    public void ReadsBindPosesBoneNameHashesAndTheRootHash()
    {
        float[] pose = [1, 0, 0, 0, 0, 1, 0, 0, 0, 0, 1, 0, 2, 3, 4, 1];
        var skin = new List<byte>();
        skin.AddRange(Int32(1));
        skin.AddRange(Floats(pose));
        skin.AddRange(Int32(1));
        skin.AddRange(U32(0xAB));
        skin.AddRange(U32(0xCD));
        var mesh = MeshReader.ParseFields(MeshBytes(2019, 4, skinArrays: skin.ToArray()), false, (2019, 4), new Dictionary<string, StreamSource>());

        Assert.True(mesh.IsOk, mesh.Error);
        Assert.Equal(pose, mesh.Value!.BindPoses);
        Assert.Equal(new uint[] { 0xAB }, mesh.Value.BoneNameHashes);
        Assert.Equal(0xCDu, mesh.Value.RootBoneNameHash);
    }

    [Fact]
    public void ReadsBoneWeightsAndIndicesFromTheSkinChannels()
    {
        byte[] channels = [.. new byte[] { 0, 0, 0, 3 }, .. new byte[44], 0, 12, 2, 4, 0, 16, 6, 4];
        byte[][] weights = [[255, 0, 0, 0], [128, 128, 0, 0], [0, 0, 0, 0]];
        byte[][] indices = [[2, 0, 0, 0], [1, 3, 0, 0], [0, 0, 0, 0]];
        var rows = new List<byte>();
        for (int v = 0; v < 3; v++)
        {
            rows.AddRange(Floats([Positions[v * 3], Positions[v * 3 + 1], Positions[v * 3 + 2]]));
            rows.AddRange(weights[v]);
            rows.AddRange(indices[v]);
        }

        var mesh = MeshReader.ParseFields(MeshBytes(2019, 4, channelTable: channels, vertexRows: rows.ToArray()), false, (2019, 4), new Dictionary<string, StreamSource>());

        Assert.True(mesh.IsOk, mesh.Error);
        Assert.Equal(new float[] { 1, 0, 0, 0, 128 / 255f, 128 / 255f, 0, 0, 0, 0, 0, 0 }, mesh.Value!.BoneWeights);
        Assert.Equal(new int[] { 2, 0, 0, 0, 1, 3, 0, 0, 0, 0, 0, 0 }, mesh.Value.BoneIndices);
    }

    [Fact]
    public void ReportsTheTriangleRangeOfEachSubMesh()
    {
        var mesh = MeshReader.ParseFields(MeshBytes(2019, 4), false, (2019, 4), new Dictionary<string, StreamSource>()).Value!;

        Assert.Equal(new[] { new MeshReader.SubMeshRange(0, 0, 3) }, mesh.SubMeshes);
    }

    [Fact]
    public void DecodesACompressedMeshFromItsPackedVectors()
    {
        var bytes = MeshBytes(2019, 4, compression: 1, compressedBlock: CompressedBlock());

        var result = MeshReader.ParseFields(bytes, false, (2019, 4), new Dictionary<string, StreamSource>());

        Assert.True(result.IsOk, result.Error);
        var mesh = result.Value!;
        Assert.Equal(new float[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 }, mesh.Vertices);
        Assert.Equal(new float[] { 10, 20, 30, 40, 50, 60 }, mesh.Uv);
        Assert.Equal(new uint[] { 0, 1, 2 }, mesh.Triangles);
        float third = MathF.Sqrt(7f / 9f);
        float diagonal = 1 / MathF.Sqrt(2);
        AssertNear([1f / 3, 1f / 3, third, 1f / 3, 1f / 3, -third, -diagonal, -diagonal, 0], mesh.Normals!);
    }

    [Fact]
    public void RefusesPackedVectorsThatAreShorterThanTheirItemCount()
    {
        var bytes = MeshBytes(2019, 4, compression: 1, compressedBlock: CompressedBlock(positions: [1]));

        var result = MeshReader.ParseFields(bytes, false, (2019, 4), new Dictionary<string, StreamSource>());

        Assert.Equal("mesh Tri compressed positions are out of range", result.Error);
    }

    private static void AssertNear(float[] expected, float[] actual)
    {
        Assert.Equal(expected.Length, actual.Length);
        for (int i = 0; i < expected.Length; i++) Assert.True(MathF.Abs(expected[i] - actual[i]) < 1e-5f, $"index {i}: expected {expected[i]} got {actual[i]}");
    }

    private static byte[] CompressedBlock(byte[]? positions = null)
    {
        var bytes = new List<byte>();
        bytes.AddRange(PackedFloats(9, 255, 0, positions ?? [1, 2, 3, 4, 5, 6, 7, 8, 9], 8));
        bytes.AddRange(PackedFloats(6, 255, 0, [10, 20, 30, 40, 50, 60], 8));
        bytes.AddRange(PackedFloats(6, 2, -1, [0xAA, 0x00], 2));
        bytes.AddRange(PackedFloats(0, 0, 0, [], 0));
        bytes.AddRange(PackedInts(0, [], 0));
        bytes.AddRange(PackedInts(3, [5], 1));
        bytes.AddRange(PackedInts(0, [], 0));
        bytes.AddRange(PackedFloats(0, 0, 0, [], 0));
        bytes.AddRange(PackedInts(0, [], 0));
        bytes.AddRange(PackedInts(0, [], 0));
        bytes.AddRange(U32(5));
        return bytes.ToArray();
    }

    private static byte[] PackedFloats(uint count, float range, float start, byte[] data, byte bitSize)
    {
        var bytes = new List<byte>(U32(count));
        bytes.AddRange(Floats([range, start]));
        bytes.AddRange(PackedTail(data, bitSize));
        return bytes.ToArray();
    }

    private static byte[] PackedInts(uint count, byte[] data, byte bitSize)
    {
        var bytes = new List<byte>(U32(count));
        bytes.AddRange(PackedTail(data, bitSize));
        return bytes.ToArray();
    }

    private static byte[] PackedTail(byte[] data, byte bitSize)
    {
        var bytes = new List<byte>(Int32(data.Length));
        bytes.AddRange(data);
        while (bytes.Count % 4 != 0) bytes.Add(0);
        bytes.Add(bitSize);
        while (bytes.Count % 4 != 0) bytes.Add(0);
        return bytes.ToArray();
    }

    [Fact]
    public void RefusesCompressedMeshes()
    {
        var result = MeshReader.ParseFields(MeshBytes(2019, 4, compression: 4), false, (2019, 4), new Dictionary<string, StreamSource>());

        Assert.Equal("compressed mesh Tri is not supported (compression 4)", result.Error);
    }

    [Fact]
    public void ReportsAStreamThatIsNotLoaded()
    {
        var bytes = MeshBytes(2019, 4, path: "archive:/CAB-1/CAB-1.resS", streamOffset: 0, streamSize: 60, inlineVertices: false);

        Assert.Equal("stream CAB-1.resS is not in the loaded files", MeshReader.ParseFields(bytes, false, (2019, 4), new Dictionary<string, StreamSource>()).Error);
    }

    [Theory]
    [InlineData("2017.4.1f1", 2017, 4)]
    [InlineData("2019.4.31f1", 2019, 4)]
    [InlineData("2022.1.0b5", 2022, 1)]
    [InlineData("garbage", 0, 0)]
    public void ParsesTheUnityVersion(string version, int major, int minor)
    {
        Assert.Equal((major, minor), MeshReader.UnityVersion(version));
    }

    private static byte[] MeshBytes(int major, int minor, byte compression = 0, byte[]? uvChannel = null, string path = "", long streamOffset = 0, long streamSize = 0, bool inlineVertices = true, byte[]? channelTable = null, byte[]? vertexRows = null, byte[]? compressedBlock = null, byte[]? skinArrays = null)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Text("Tri"));
        bytes.AddRange(Int32(1));
        bytes.AddRange(U32(0));
        bytes.AddRange(U32(3));
        bytes.AddRange(U32(0));
        bytes.AddRange(U32(0));
        bytes.AddRange(U32(0));
        bytes.AddRange(U32(3));
        bytes.AddRange(new byte[24]);
        for (int i = 0; i < 4; i++) bytes.AddRange(Int32(0));
        bytes.AddRange(skinArrays ?? new byte[12]);
        if (major >= 2019)
        {
            bytes.AddRange(Int32(0));
            bytes.AddRange(Int32(0));
        }
        bytes.AddRange([compression, 1, 0, 0]);
        bytes.AddRange(Int32(0));
        bytes.AddRange(Int32(6));
        bytes.AddRange([0, 0, 1, 0, 2, 0, 0, 0]);
        bytes.AddRange(U32(3));
        byte[] defaultChannels = [0, 0, 0, 3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];
        byte[] channelBytes = channelTable ?? [.. defaultChannels, .. uvChannel ?? new byte[] { 0, 12, 0, 2 }];
        bytes.AddRange(Int32(channelBytes.Length / 4));
        bytes.AddRange(channelBytes);
        byte[] rows = vertexRows ?? VertexRows();
        if (inlineVertices)
        {
            bytes.AddRange(Int32(rows.Length));
            bytes.AddRange(rows);
        }
        else
        {
            bytes.AddRange(Int32(0));
        }
        bytes.AddRange(compressedBlock ?? new byte[164]);
        bytes.AddRange(new byte[24]);
        bytes.AddRange(Int32(0));
        if (major >= 5)
        {
            bytes.AddRange(Int32(0));
            bytes.AddRange(Int32(0));
        }
        if (major > 2018 || (major == 2018 && minor >= 2)) bytes.AddRange(new byte[8]);
        if (major > 2018 || (major == 2018 && minor >= 3))
        {
            if (major >= 2020) bytes.AddRange(U64((ulong)streamOffset));
            else bytes.AddRange(U32((uint)streamOffset));
            bytes.AddRange(U32((uint)streamSize));
            bytes.AddRange(Text(path));
        }
        return bytes.ToArray();
    }

    private static byte[] VertexRows() =>
        Floats([2, 0, 0, 0, 0, 3, 0, 0, 1, 0, 2, 1, 0, 0, 1]);

    private static byte[] U64(ulong value)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] Floats(float[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 4), values[i]);
        return bytes;
    }

    private static byte[] Int32(int value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] U32(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] Text(string value)
    {
        var encoded = Encoding.UTF8.GetBytes(value);
        var bytes = new List<byte>();
        bytes.AddRange(Int32(encoded.Length));
        bytes.AddRange(encoded);
        while (bytes.Count % 4 != 0) bytes.Add(0);
        return bytes.ToArray();
    }
}
