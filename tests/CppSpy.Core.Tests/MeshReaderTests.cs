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

    private static byte[] MeshBytes(int major, int minor, byte compression = 0, byte[]? uvChannel = null, string path = "", long streamOffset = 0, long streamSize = 0, bool inlineVertices = true)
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
        for (int i = 0; i < 6; i++) bytes.AddRange(Int32(0));
        bytes.AddRange(U32(0));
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
        bytes.AddRange(Int32(5));
        bytes.AddRange([0, 0, 0, 3]);
        bytes.AddRange([0, 0, 0, 0]);
        bytes.AddRange([0, 0, 0, 0]);
        bytes.AddRange([0, 0, 0, 0]);
        bytes.AddRange(uvChannel ?? [0, 12, 0, 2]);
        if (inlineVertices)
        {
            bytes.AddRange(Int32(60));
            bytes.AddRange(VertexRows());
        }
        else
        {
            bytes.AddRange(Int32(0));
        }
        bytes.AddRange(new byte[164]);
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
