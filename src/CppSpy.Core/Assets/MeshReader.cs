namespace CppSpy.Core.Assets;

public static class MeshReader
{
    public sealed record MeshData(string Name, int VertexCount, float[] Vertices, float[]? Normals, float[]? Uv, IReadOnlyList<uint> Triangles, int SkippedSubMeshes);

    private const int MeshClassId = 43;
    private const int MinimumMajor = 2018;
    private const int TrianglesTopology = 0;
    private const int TriangleStripTopology = 1;
    private const int VertexChannel = 0;
    private const int NormalChannel = 1;
    private const int Uv0Channel = 4;
    private const int FormatFloat = 0;
    private const int FormatFloat16 = 1;
    private const int FormatUNorm8 = 2;
    private const int FormatSNorm8 = 3;
    private const int FormatUNorm16 = 4;
    private const int FormatSNorm16 = 5;

    public static Result<MeshData> Read(SerializedFile file, SerializedObject obj, IReadOnlyDictionary<string, byte[]> streams)
    {
        if (obj.ClassId != MeshClassId) return Result<MeshData>.Fail("object is not a Mesh");
        var (major, minor) = UnityVersion(file.UnityVersion);
        if (major < MinimumMajor) return Result<MeshData>.Fail($"meshes from unity {major} are not supported, only unity 2018 and later");
        var bytes = file.ObjectBytes(obj);
        return bytes.IsOk ? ParseFields(bytes.Value!, file.BigEndian, (major, minor), streams) : Result<MeshData>.Fail(bytes.Error!);
    }

    internal static (int Major, int Minor) UnityVersion(string version)
    {
        var parts = version.Split('.');
        return parts.Length >= 2 && int.TryParse(parts[0], out int major) && int.TryParse(parts[1].TakeWhile(char.IsDigit).ToArray(), out int minor)
            ? (major, minor)
            : (0, 0);
    }

    internal static Result<MeshData> ParseFields(byte[] objectBytes, bool bigEndian, (int Major, int Minor) unity, IReadOnlyDictionary<string, byte[]> streams)
    {
        try
        {
            var c = new ByteCursor(objectBytes, 0, objectBytes.Length, bigEndian);
            string name = c.ReadLengthPrefixedString();
            var subMeshes = ReadSubMeshes(c);
            SkipBlendShapes(c);
            c.Skip(64L * Count(c, 64));
            c.Skip(4L * Count(c, 4));
            c.ReadUInt32();
            if (unity.Major >= 2019)
            {
                c.Skip(24L * Count(c, 24));
                c.Skip(4L * Count(c, 4));
            }
            byte compression = c.ReadByte();
            c.ReadBool();
            c.ReadBool();
            c.ReadBool();
            c.Align4();
            int indexFormat = c.ReadInt32();
            bool use16Bit = indexFormat == 0;
            var indexBytes = c.ReadBytes(Count(c, 1));
            var indices = ReadIndices(indexBytes, use16Bit);
            if (use16Bit) c.Align4();
            uint vertexCount = c.ReadUInt32();
            var channels = ReadChannels(c);
            byte[] vertexData = c.ReadBytes(Count(c, 1));
            c.Align4();
            SkipCompressedMesh(c);
            c.Skip(24);
            c.ReadInt32();
            if (unity.Major > 2022 || (unity.Major == 2022 && unity.Minor >= 1)) c.ReadInt32();
            if (unity.Major >= 5)
            {
                c.Skip(Count(c, 1));
                c.Align4();
                c.Skip(Count(c, 1));
                c.Align4();
            }
            if (unity.Major > 2018 || (unity.Major == 2018 && unity.Minor >= 2)) c.Skip(8);
            string path = "";
            long streamOffset = 0;
            long streamSize = 0;
            if (unity.Major > 2018 || (unity.Major == 2018 && unity.Minor >= 3))
            {
                c.Align4();
                streamOffset = unity.Major >= 2020 ? (long)c.ReadUInt64() : c.ReadUInt32();
                streamSize = c.ReadUInt32();
                path = c.ReadLengthPrefixedString();
            }
            if (compression != 0) return Result<MeshData>.Fail($"compressed mesh {name} is not supported (compression {compression})");
            if (path.Length > 0 && vertexCount > 0)
            {
                var streamed = StreamBytes(path, streamOffset, streamSize, streams);
                if (!streamed.IsOk) return Result<MeshData>.Fail(streamed.Error!);
                vertexData = streamed.Value!;
            }
            return DecodeVertices(name, (int)vertexCount, channels, vertexData, subMeshes, indices, use16Bit);
        }
        catch (AssetFormatException exception)
        {
            return Result<MeshData>.Fail(exception.Message);
        }
    }

    private static List<(uint FirstByte, uint IndexCount, int Topology, uint BaseVertex)> ReadSubMeshes(ByteCursor c)
    {
        int count = Count(c, 48);
        var result = new List<(uint, uint, int, uint)>(count);
        for (int i = 0; i < count; i++)
        {
            uint firstByte = c.ReadUInt32();
            uint indexCount = c.ReadUInt32();
            int topology = c.ReadInt32();
            uint baseVertex = c.ReadUInt32();
            c.ReadUInt32();
            c.ReadUInt32();
            c.Skip(24);
            result.Add((firstByte, indexCount, topology, baseVertex));
        }
        return result;
    }

    private static void SkipBlendShapes(ByteCursor c)
    {
        c.Skip(40L * Count(c, 40));
        c.Skip(12L * Count(c, 12));
        int channels = Count(c, 12);
        for (int i = 0; i < channels; i++)
        {
            c.ReadLengthPrefixedString();
            c.Skip(12);
        }
        c.Skip(4L * Count(c, 4));
    }

    private static List<(byte Stream, byte Offset, byte Format, byte Dimension)> ReadChannels(ByteCursor c)
    {
        int count = Count(c, 4);
        var channels = new List<(byte, byte, byte, byte)>(count);
        for (int i = 0; i < count; i++)
        {
            byte stream = c.ReadByte();
            byte offset = c.ReadByte();
            byte format = c.ReadByte();
            byte dimension = (byte)(c.ReadByte() & 0xF);
            channels.Add((stream, offset, format, dimension));
        }
        return channels;
    }

    private static void SkipCompressedMesh(ByteCursor c)
    {
        for (int i = 0; i < 4; i++) SkipPackedFloats(c);
        for (int i = 0; i < 3; i++) SkipPackedInts(c);
        SkipPackedFloats(c);
        for (int i = 0; i < 2; i++) SkipPackedInts(c);
        c.ReadUInt32();
    }

    private static void SkipPackedFloats(ByteCursor c)
    {
        c.ReadUInt32();
        c.Skip(8);
        c.Skip(Count(c, 1));
        c.ReadByte();
        c.Align4();
    }

    private static void SkipPackedInts(ByteCursor c)
    {
        c.ReadUInt32();
        c.Skip(Count(c, 1));
        c.ReadByte();
        c.Align4();
    }

    private static uint[] ReadIndices(byte[] bytes, bool use16Bit)
    {
        int size = use16Bit ? 2 : 4;
        var indices = new uint[bytes.Length / size];
        for (int i = 0; i < indices.Length; i++)
            indices[i] = use16Bit ? BitConverter.ToUInt16(bytes, i * 2) : BitConverter.ToUInt32(bytes, i * 4);
        return indices;
    }

    private static Result<byte[]> StreamBytes(string path, long offset, long size, IReadOnlyDictionary<string, byte[]> streams)
    {
        string name = Path.GetFileName(path);
        if (!streams.TryGetValue(name, out var data)) return Result<byte[]>.Fail($"stream {name} is not in the loaded files");
        if (offset < 0 || size < 0 || offset + size > data.Length) return Result<byte[]>.Fail("mesh data is out of range of its stream");
        return Result<byte[]>.Ok(data.AsSpan((int)offset, (int)size).ToArray());
    }

    private static Result<MeshData> DecodeVertices(string name, int vertexCount, List<(byte Stream, byte Offset, byte Format, byte Dimension)> channels, byte[] data,
        List<(uint FirstByte, uint IndexCount, int Topology, uint BaseVertex)> subMeshes, uint[] indices, bool use16Bit)
    {
        if (vertexCount <= 0) return Result<MeshData>.Fail($"mesh {name} has no vertices");
        if (!channels.Any(channel => channel.Dimension > 0)) return Result<MeshData>.Fail($"mesh {name} has no vertex channels");
        int streamCount = channels.Max(channel => channel.Stream) + 1;
        var streamBase = new long[streamCount];
        var streamStride = new long[streamCount];
        long offset = 0;
        for (int s = 0; s < streamCount; s++)
        {
            long stride = channels.Where(channel => channel.Stream == s && channel.Dimension > 0).Sum(channel => (long)channel.Dimension * ComponentSize(channel.Format));
            streamBase[s] = offset;
            streamStride[s] = stride;
            offset = (offset + vertexCount * stride + 15) & ~15L;
        }

        float[]? vertices = null;
        float[]? normals = null;
        float[]? uv = null;
        for (int chn = 0; chn < channels.Count; chn++)
        {
            var channel = channels[chn];
            if (channel.Dimension == 0 || chn is not (VertexChannel or NormalChannel or Uv0Channel)) continue;
            int size = ComponentSize(channel.Format);
            if (!IsFloatFormat(channel.Format)) return Result<MeshData>.Fail($"mesh {name} channel {chn} format {channel.Format} is not supported");
            int dimension = channel.Dimension;
            var target = new float[vertexCount * dimension];
            for (int v = 0; v < vertexCount; v++)
            {
                long at = streamBase[channel.Stream] + channel.Offset + streamStride[channel.Stream] * v;
                for (int d = 0; d < dimension; d++)
                {
                    long component = at + (long)d * size;
                    if (component < 0 || component + size > data.Length) return Result<MeshData>.Fail("mesh vertex data is out of range");
                    target[v * dimension + d] = ReadComponent(data, component, channel.Format);
                }
            }
            if (chn == VertexChannel) vertices = target;
            else if (chn == NormalChannel) normals = target;
            else uv = target;
        }

        if (vertices is null) return Result<MeshData>.Fail($"mesh {name} has no vertex positions");
        var triangles = new List<uint>();
        int skipped = 0;
        foreach (var sub in subMeshes)
        {
            if (sub.Topology is not (TrianglesTopology or TriangleStripTopology))
            {
                skipped++;
                continue;
            }
            long first = sub.FirstByte / (use16Bit ? 2 : 4);
            if (first + sub.IndexCount > indices.Length) return Result<MeshData>.Fail($"mesh {name} submesh indices are out of range");
            var sequence = indices.AsSpan((int)first, (int)sub.IndexCount);
            if (sub.Topology == TrianglesTopology)
            {
                for (int i = 0; i + 2 < sequence.Length; i += 3)
                    for (int k = 0; k < 3; k++) triangles.Add(sequence[i + k] + sub.BaseVertex);
            }
            else
            {
                for (int i = 0; i + 2 < sequence.Length; i++)
                {
                    if (sequence[i] == sequence[i + 1] || sequence[i] == sequence[i + 2] || sequence[i + 1] == sequence[i + 2]) continue;
                    uint a = sequence[i] + sub.BaseVertex;
                    uint b = sequence[i + 1] + sub.BaseVertex;
                    uint c = sequence[i + 2] + sub.BaseVertex;
                    if (i % 2 == 0) triangles.AddRange([a, b, c]);
                    else triangles.AddRange([b, a, c]);
                }
            }
        }
        return Result<MeshData>.Ok(new MeshData(name, vertexCount, vertices, normals, uv, triangles, skipped));
    }

    private static bool IsFloatFormat(int format) => format is FormatFloat or FormatFloat16 or FormatUNorm8 or FormatSNorm8 or FormatUNorm16 or FormatSNorm16;

    private static int ComponentSize(int format) => format switch
    {
        FormatFloat => 4,
        FormatFloat16 => 2,
        FormatUNorm16 => 2,
        FormatSNorm16 => 2,
        FormatUNorm8 => 1,
        FormatSNorm8 => 1,
        _ => 4,
    };

    private static float ReadComponent(byte[] data, long at, int format) => format switch
    {
        FormatFloat => BitConverter.ToSingle(data, (int)at),
        FormatFloat16 => (float)BitConverter.ToHalf(data, (int)at),
        FormatUNorm8 => data[at] / 255f,
        FormatSNorm8 => Math.Max((sbyte)data[at] / 127f, -1f),
        FormatUNorm16 => BitConverter.ToUInt16(data, (int)at) / 65535f,
        FormatSNorm16 => Math.Max(BitConverter.ToInt16(data, (int)at) / 32767f, -1f),
        _ => 0f,
    };

    private static int Count(ByteCursor c, long elementSize)
    {
        int count = c.ReadInt32();
        if (count < 0 || count * elementSize > c.Remaining) throw new AssetFormatException("mesh array count is out of range");
        return count;
    }
}
