namespace CppSpy.Core.Assets;

public static class MeshReader
{
    public sealed record MeshData(string Name, int VertexCount, float[] Vertices, float[]? Normals, float[]? Uv, IReadOnlyList<uint> Triangles, int SkippedSubMeshes, float[]? Colors = null, float[]? Uv1 = null, IReadOnlyList<SubMeshRange>? SubMeshes = null, float[]? BoneWeights = null, int[]? BoneIndices = null, float[]? BindPoses = null, uint[]? BoneNameHashes = null, uint RootBoneNameHash = 0);

    public sealed record SubMeshRange(int SubMesh, int FirstIndex, int IndexCount);

    private sealed record SubMesh(uint FirstByte, uint IndexCount, int Topology, uint BaseVertex);

    private sealed record TriangleList(List<uint> Triangles, int Skipped, List<SubMeshRange> Ranges);

    private sealed record PackedVector(long Count, float Range, float Start, byte[] Data, int BitSize);

    private sealed record CompressedMesh(PackedVector Vertices, PackedVector Uv, PackedVector Normals, PackedVector NormalSigns, PackedVector Colors, PackedVector Triangles, uint UvInfo);

    private const int MeshClassId = 43;
    private const int MinimumMajor = 2018;
    private const int TrianglesTopology = 0;
    private const int TriangleStripTopology = 1;
    private const int VertexChannel = 0;
    private const int NormalChannel = 1;
    private const int ColorChannel = 3;
    private const int BoneWeightChannel = 12;
    private const int BoneIndexChannel = 13;
    private const int Uv0Channel = 4;
    private const int Uv1Channel = 5;
    private const int FormatFloat = 0;
    private const int FormatFloat16 = 1;
    private const int FormatUNorm8 = 2;
    private const int FormatSNorm8 = 3;
    private const int FormatUNorm16 = 4;
    private const int FormatSNorm16 = 5;
    private const int MaxPackedItems = 1 << 24;
    private const int MaxPackedBits = 32;

    public static Result<MeshData> Read(SerializedFile file, SerializedObject obj, IReadOnlyDictionary<string, StreamSource> streams)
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

    internal static Result<MeshData> ParseFields(byte[] objectBytes, bool bigEndian, (int Major, int Minor) unity, IReadOnlyDictionary<string, StreamSource> streams)
    {
        try
        {
            var c = new ByteCursor(objectBytes, 0, objectBytes.Length, bigEndian);
            string name = c.ReadLengthPrefixedString();
            var subMeshes = ReadSubMeshes(c);
            SkipBlendShapes(c);
            var bindPoses = ReadBindPoses(c);
            var boneNameHashes = ReadNameHashes(c);
            uint rootBoneNameHash = c.ReadUInt32();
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
            var channels = ReadChannels(c, unity.Major);
            byte[] vertexData = c.ReadBytes(Count(c, 1));
            c.Align4();
            var compressed = ReadCompressedMesh(c);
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
            if (compressed.Vertices.Count > 0) return WithBones(DecodeCompressed(name, (int)vertexCount, compressed, subMeshes, indices, use16Bit), bindPoses, boneNameHashes, rootBoneNameHash);
            if (compression != 0) return Result<MeshData>.Fail($"compressed mesh {name} is not supported (compression {compression})");
            if (path.Length > 0 && vertexCount > 0)
            {
                var streamed = StreamSource.Read(streams, path, streamOffset, streamSize, "mesh");
                if (!streamed.IsOk) return Result<MeshData>.Fail(streamed.Error!);
                vertexData = streamed.Value!;
            }
            return WithBones(DecodeVertices(name, (int)vertexCount, channels, vertexData, subMeshes, indices, use16Bit), bindPoses, boneNameHashes, rootBoneNameHash);
        }
        catch (AssetFormatException exception)
        {
            return Result<MeshData>.Fail(exception.Message);
        }
    }

    private static float[] ReadBindPoses(ByteCursor c)
    {
        int count = Count(c, 64);
        var bytes = c.ReadBytes(64L * count);
        var poses = new float[count * 16];
        for (int i = 0; i < poses.Length; i++) poses[i] = BitConverter.ToSingle(bytes, i * 4);
        return poses;
    }

    private static uint[] ReadNameHashes(ByteCursor c)
    {
        int count = Count(c, 4);
        var hashes = new uint[count];
        for (int i = 0; i < count; i++) hashes[i] = c.ReadUInt32();
        return hashes;
    }

    private static Result<MeshData> WithBones(Result<MeshData> mesh, float[] bindPoses, uint[] boneNameHashes, uint rootBoneNameHash) =>
        mesh.IsOk ? Result<MeshData>.Ok(mesh.Value! with { BindPoses = bindPoses, BoneNameHashes = boneNameHashes, RootBoneNameHash = rootBoneNameHash }) : mesh;

    private static List<SubMesh> ReadSubMeshes(ByteCursor c)
    {
        int count = Count(c, 48);
        var result = new List<SubMesh>(count);
        for (int i = 0; i < count; i++)
        {
            uint firstByte = c.ReadUInt32();
            uint indexCount = c.ReadUInt32();
            int topology = c.ReadInt32();
            uint baseVertex = c.ReadUInt32();
            c.ReadUInt32();
            c.ReadUInt32();
            c.Skip(24);
            result.Add(new SubMesh(firstByte, indexCount, topology, baseVertex));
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

    private static List<(byte Stream, byte Offset, byte Format, byte Dimension)> ReadChannels(ByteCursor c, int unityMajor)
    {
        int count = Count(c, 4);
        var channels = new List<(byte, byte, byte, byte)>(count);
        for (int i = 0; i < count; i++)
        {
            byte stream = c.ReadByte();
            byte offset = c.ReadByte();
            byte format = c.ReadByte();
            if (unityMajor < 2019 && format > FormatUNorm8) format--;
            byte dimension = (byte)(c.ReadByte() & 0xF);
            channels.Add((stream, offset, format, dimension));
        }
        return channels;
    }

    private static CompressedMesh ReadCompressedMesh(ByteCursor c)
    {
        var vertices = ReadPackedFloats(c);
        var uv = ReadPackedFloats(c);
        var normals = ReadPackedFloats(c);
        SkipPackedFloats(c);
        SkipPackedInts(c);
        var normalSigns = ReadPackedInts(c);
        SkipPackedInts(c);
        var colors = ReadPackedFloats(c);
        SkipPackedInts(c);
        var triangles = ReadPackedInts(c);
        uint uvInfo = c.ReadUInt32();
        return new CompressedMesh(vertices, uv, normals, normalSigns, colors, triangles, uvInfo);
    }

    private static PackedVector ReadPackedFloats(ByteCursor c)
    {
        long count = c.ReadUInt32();
        float range = BitConverter.UInt32BitsToSingle(c.ReadUInt32());
        float start = BitConverter.UInt32BitsToSingle(c.ReadUInt32());
        byte[] data = c.ReadBytes(Count(c, 1));
        c.Align4();
        int bitSize = c.ReadByte();
        c.Align4();
        return new PackedVector(count, range, start, data, bitSize);
    }

    private static PackedVector ReadPackedInts(ByteCursor c)
    {
        long count = c.ReadUInt32();
        byte[] data = c.ReadBytes(Count(c, 1));
        c.Align4();
        int bitSize = c.ReadByte();
        c.Align4();
        return new PackedVector(count, 0, 0, data, bitSize);
    }

    private static void SkipPackedFloats(ByteCursor c) => ReadPackedFloats(c);

    private static void SkipPackedInts(ByteCursor c) => ReadPackedInts(c);

    private static uint[] ReadIndices(byte[] bytes, bool use16Bit)
    {
        int size = use16Bit ? 2 : 4;
        var indices = new uint[bytes.Length / size];
        for (int i = 0; i < indices.Length; i++)
            indices[i] = use16Bit ? BitConverter.ToUInt16(bytes, i * 2) : BitConverter.ToUInt32(bytes, i * 4);
        return indices;
    }

    private static Result<MeshData> DecodeVertices(string name, int vertexCount, List<(byte Stream, byte Offset, byte Format, byte Dimension)> channels, byte[] data,
        List<SubMesh> subMeshes, uint[] indices, bool use16Bit)
    {
        if (vertexCount > data.Length) return Result<MeshData>.Fail("mesh vertex data is out of range");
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
        float[]? colors = null;
        float[]? uv1 = null;
        float[]? boneWeights = null;
        float[]? boneIndexValues = null;
        for (int chn = 0; chn < channels.Count; chn++)
        {
            var channel = channels[chn];
            if (channel.Dimension == 0 || chn is not (VertexChannel or NormalChannel or ColorChannel or Uv0Channel or Uv1Channel or BoneWeightChannel or BoneIndexChannel)) continue;
            int size = ComponentSize(channel.Format);
            bool isIndex = chn == BoneIndexChannel;
            if (!IsFloatFormat(channel.Format) && !(isIndex && IsIntegerFormat(channel.Format)))
            {
                if (chn != VertexChannel) continue;
                return Result<MeshData>.Fail($"mesh {name} channel {chn} format {channel.Format} is not supported");
            }
            int kept = chn is Uv0Channel or Uv1Channel ? 2 : chn is ColorChannel or BoneWeightChannel or BoneIndexChannel ? 4 : 3;
            int stored = Math.Min(kept, (int)channel.Dimension);
            if (stored < kept && chn == VertexChannel) return Result<MeshData>.Fail($"mesh {name} channel {chn} has {channel.Dimension} components");
            if (stored < kept && chn is (NormalChannel or Uv0Channel or Uv1Channel)) continue;
            var target = new float[vertexCount * kept];
            if (stored < kept && chn == ColorChannel) Array.Fill(target, 1f);
            for (int v = 0; v < vertexCount; v++)
            {
                long at = streamBase[channel.Stream] + channel.Offset + streamStride[channel.Stream] * v;
                for (int d = 0; d < stored; d++)
                {
                    long component = at + (long)d * size;
                    if (component < 0 || component + size > data.Length) return Result<MeshData>.Fail("mesh vertex data is out of range");
                    target[v * kept + d] = ReadComponent(data, component, channel.Format);
                }
            }
            if (chn == VertexChannel) vertices = target;
            else if (chn == NormalChannel) normals = target;
            else if (chn == ColorChannel) colors = target;
            else if (chn == Uv0Channel) uv = target;
            else if (chn == Uv1Channel) uv1 = target;
            else if (chn == BoneWeightChannel) boneWeights = target;
            else boneIndexValues = target;
        }

        if (vertices is null) return Result<MeshData>.Fail($"mesh {name} has no vertex positions");
        var built = BuildTriangles(name, subMeshes, indices, use16Bit);
        return built.IsOk
            ? Result<MeshData>.Ok(new MeshData(name, vertexCount, vertices, normals, uv, built.Value!.Triangles, built.Value.Skipped, colors, uv1, built.Value.Ranges, boneWeights, boneIndexValues?.Select(value => (int)value).ToArray()))
            : Result<MeshData>.Fail(built.Error!);
    }

    private static Result<MeshData> DecodeCompressed(string name, int vertexCount, CompressedMesh packed, List<SubMesh> subMeshes, uint[] indices, bool use16Bit)
    {
        if (vertexCount <= 0 || packed.Vertices.Count != vertexCount * 3L) return Result<MeshData>.Fail($"mesh {name} compressed positions do not match its vertex count");
        var vertices = UnpackFloats(packed.Vertices, 0, packed.Vertices.Count);
        if (vertices is null) return Result<MeshData>.Fail($"mesh {name} compressed positions are out of range");
        float[]? normals = null;
        if (packed.Normals.Count > 0)
        {
            normals = DecodeCompressedNormals(packed, vertexCount);
            if (normals is null) return Result<MeshData>.Fail($"mesh {name} compressed normals are out of range");
        }
        float[]? uv0 = null;
        float[]? uv1 = null;
        if (packed.Uv.Count > 0)
        {
            foreach (var (channel, dimension, start) in CompressedUvLayout(packed.UvInfo, packed.Uv.Count, vertexCount))
            {
                if (channel > 1) continue;
                var values = UnpackFloats(packed.Uv, start, (long)dimension * vertexCount);
                if (values is null) return Result<MeshData>.Fail($"mesh {name} compressed uvs are out of range");
                if (channel == 0) uv0 = TwoComponents(values, dimension, vertexCount);
                else uv1 = TwoComponents(values, dimension, vertexCount);
            }
        }
        float[]? colors = null;
        if (packed.Colors.Count == vertexCount * 4L)
        {
            colors = UnpackFloats(packed.Colors, 0, packed.Colors.Count);
            if (colors is null) return Result<MeshData>.Fail($"mesh {name} compressed colors are out of range");
        }
        uint[] source = indices;
        if (source.Length == 0 && packed.Triangles.Count > 0)
        {
            var triangles = UnpackInts(packed.Triangles, 0, packed.Triangles.Count);
            if (triangles is null) return Result<MeshData>.Fail($"mesh {name} compressed triangles are out of range");
            source = triangles;
        }
        var built = BuildTriangles(name, subMeshes, source, use16Bit);
        return built.IsOk
            ? Result<MeshData>.Ok(new MeshData(name, vertexCount, vertices, normals, uv0, built.Value!.Triangles, built.Value.Skipped, colors, uv1, built.Value.Ranges))
            : Result<MeshData>.Fail(built.Error!);
    }

    private static float[]? DecodeCompressedNormals(CompressedMesh packed, int vertexCount)
    {
        var xy = UnpackFloats(packed.Normals, 0, vertexCount * 2L);
        var signs = UnpackInts(packed.NormalSigns, 0, vertexCount);
        if (xy is null || signs is null) return null;
        var normals = new float[vertexCount * 3];
        for (int v = 0; v < vertexCount; v++)
        {
            float x = xy[v * 2];
            float y = xy[v * 2 + 1];
            float zsqr = 1 - x * x - y * y;
            float z;
            if (zsqr >= 0)
            {
                z = MathF.Sqrt(zsqr);
            }
            else
            {
                float length = MathF.Sqrt(x * x + y * y);
                x /= length;
                y /= length;
                z = 0;
            }
            if (signs[v] == 0) z = -z;
            normals[v * 3] = x;
            normals[v * 3 + 1] = y;
            normals[v * 3 + 2] = z;
        }
        return normals;
    }

    private static List<(int Channel, int Dimension, long Start)> CompressedUvLayout(uint info, long count, int vertexCount)
    {
        var layout = new List<(int, int, long)>();
        if (info == 0)
        {
            layout.Add((0, 2, 0));
            if (count >= vertexCount * 4L) layout.Add((1, 2, vertexCount * 2L));
            return layout;
        }
        long start = 0;
        for (int channel = 0; channel < 8; channel++)
        {
            uint bits = (info >> (channel * 4)) & 0xF;
            if ((bits & 4) == 0) continue;
            int dimension = 1 + (int)(bits & 3);
            layout.Add((channel, dimension, start));
            start += (long)dimension * vertexCount;
        }
        return layout;
    }

    private static float[] TwoComponents(float[] values, int dimension, int vertexCount)
    {
        var target = new float[vertexCount * 2];
        for (int v = 0; v < vertexCount; v++)
        {
            target[v * 2] = values[v * dimension];
            if (dimension > 1) target[v * 2 + 1] = values[v * dimension + 1];
        }
        return target;
    }

    private static uint[]? UnpackInts(PackedVector packed, long start, long count)
    {
        if (count < 0 || count > MaxPackedItems || packed.BitSize < 0 || packed.BitSize > MaxPackedBits) return null;
        long firstBit = start * packed.BitSize;
        if (start < 0 || firstBit + count * packed.BitSize > packed.Data.Length * 8L) return null;
        var result = new uint[count];
        for (int i = 0; i < count; i++)
        {
            long bit = firstBit + (long)i * packed.BitSize;
            uint value = 0;
            for (int b = 0; b < packed.BitSize; b++)
            {
                long position = bit + b;
                value |= (uint)((packed.Data[position >> 3] >> (int)(position & 7)) & 1) << b;
            }
            result[i] = value;
        }
        return result;
    }

    private static float[]? UnpackFloats(PackedVector packed, long start, long count)
    {
        var quantized = UnpackInts(packed, start, count);
        if (quantized is null) return null;
        double scale = packed.BitSize == 0 ? 0 : packed.Range / ((1L << packed.BitSize) - 1);
        var result = new float[quantized.Length];
        for (int i = 0; i < quantized.Length; i++) result[i] = (float)(quantized[i] * scale + packed.Start);
        return result;
    }

    private static Result<TriangleList> BuildTriangles(string name, List<SubMesh> subMeshes, uint[] indices, bool use16Bit)
    {
        var triangles = new List<uint>();
        var ranges = new List<SubMeshRange>();
        int skipped = 0;
        for (int subIndex = 0; subIndex < subMeshes.Count; subIndex++)
        {
            var sub = subMeshes[subIndex];
            if (sub.Topology is not (TrianglesTopology or TriangleStripTopology))
            {
                skipped++;
                continue;
            }
            long first = sub.FirstByte / (use16Bit ? 2 : 4);
            if (first + sub.IndexCount > indices.Length) return Result<TriangleList>.Fail($"mesh {name} submesh indices are out of range");
            var sequence = indices.AsSpan((int)first, (int)sub.IndexCount);
            int firstTriangle = triangles.Count;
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
            ranges.Add(new SubMeshRange(subIndex, firstTriangle, triangles.Count - firstTriangle));
        }
        return Result<TriangleList>.Ok(new TriangleList(triangles, skipped, ranges));
    }

    private static bool IsIntegerFormat(int format) => format is 6 or 7 or 8 or 9 or 10 or 11;

    private static bool IsFloatFormat(int format) => format is FormatFloat or FormatFloat16 or FormatUNorm8 or FormatSNorm8 or FormatUNorm16 or FormatSNorm16;

    private static int ComponentSize(int format) => format switch
    {
        FormatFloat => 4,
        FormatFloat16 => 2,
        FormatUNorm16 => 2,
        FormatSNorm16 => 2,
        FormatUNorm8 => 1,
        FormatSNorm8 => 1,
        6 or 7 => 1,
        8 or 9 => 2,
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
        6 => data[at],
        7 => (sbyte)data[at],
        8 => BitConverter.ToUInt16(data, (int)at),
        9 => BitConverter.ToInt16(data, (int)at),
        10 or 11 => BitConverter.ToInt32(data, (int)at),
        _ => 0f,
    };

    private static int Count(ByteCursor c, long elementSize)
    {
        int count = c.ReadInt32();
        if (count < 0 || count * elementSize > c.Remaining) throw new AssetFormatException("mesh array count is out of range");
        return count;
    }
}
