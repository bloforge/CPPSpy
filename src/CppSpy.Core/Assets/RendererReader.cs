namespace CppSpy.Core.Assets;

public static class RendererReader
{
    public const int MeshRendererClassId = 23;
    public const int SkinnedMeshRendererClassId = 137;
    private const int PointerSize = 12;
    private const int MinimumMajor = 2018;

    public sealed record RendererData(IReadOnlyList<ObjectPointer> Materials, ObjectPointer? Mesh, IReadOnlyList<ObjectPointer>? Bones = null);

    public static Result<RendererData> Read(SerializedFile file, SerializedObject obj)
    {
        if (obj.ClassId is not (MeshRendererClassId or SkinnedMeshRendererClassId)) return Result<RendererData>.Fail("object is not a renderer");
        var (major, minor) = MeshReader.UnityVersion(file.UnityVersion);
        if (major < MinimumMajor) return Result<RendererData>.Fail($"renderers from unity {major} are not supported, only unity 2018 and later");
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return Result<RendererData>.Fail(bytes.Error!);
        try
        {
            var cursor = new ByteCursor(bytes.Value!, 0, bytes.Value!.Length, file.BigEndian);
            cursor.Skip(PointerSize);
            var materials = ReadBase(cursor, (major, minor));
            if (obj.ClassId == SkinnedMeshRendererClassId)
            {
                cursor.ReadInt32();
                cursor.ReadBool();
                cursor.ReadBool();
                cursor.Align4();
                var mesh = ReadPointer(cursor);
                int boneCount = cursor.ReadInt32();
                if (boneCount < 0 || (long)boneCount * PointerSize > cursor.Remaining) throw new AssetFormatException("bone count is out of range");
                var bones = new List<ObjectPointer>(boneCount);
                for (int i = 0; i < boneCount; i++) bones.Add(ReadPointer(cursor));
                return Result<RendererData>.Ok(new RendererData(materials, mesh, bones));
            }
            ReadPointer(cursor);
            ReadPointer(cursor);
            if (cursor.Remaining != 0) return Result<RendererData>.Fail($"renderer {obj.PathId} does not end where its layout says");
            return Result<RendererData>.Ok(new RendererData(materials, null));
        }
        catch (AssetFormatException exception)
        {
            return Result<RendererData>.Fail(exception.Message);
        }
    }

    internal static ObjectPointer ReadPointer(ByteCursor cursor)
    {
        int fileId = cursor.ReadInt32();
        return new ObjectPointer(fileId, cursor.ReadInt64());
    }

    private static IReadOnlyList<ObjectPointer> ReadBase(ByteCursor c, (int Major, int Minor) unity)
    {
        int major = unity.Major;
        int minor = unity.Minor;
        c.ReadBool();
        c.ReadByte();
        c.ReadByte();
        c.ReadByte();
        if (major >= 2021) c.ReadByte();
        c.ReadByte();
        c.ReadByte();
        c.ReadByte();
        if (major > 2019 || (major == 2019 && minor >= 3)) c.ReadByte();
        if (major >= 2020) c.ReadByte();
        if (major >= 6000)
        {
            c.ReadByte();
            c.ReadByte();
        }
        c.Align4();
        c.ReadUInt32();
        if (major > 2018 || (major == 2018 && minor >= 3)) c.ReadInt32();
        if (major >= 6000) c.ReadUInt32();
        c.ReadUInt16();
        c.ReadUInt16();
        c.Skip(16);
        c.Skip(16);
        int count = c.ReadInt32();
        if (count < 0 || (long)count * PointerSize > c.Remaining) throw new AssetFormatException("material count is out of range");
        var materials = new List<ObjectPointer>(count);
        for (int i = 0; i < count; i++) materials.Add(ReadPointer(c));
        c.ReadUInt16();
        c.ReadUInt16();
        for (int i = 0; i < 3; i++) ReadPointer(c);
        c.ReadUInt32();
        c.ReadUInt16();
        c.Align4();
        return materials;
    }
}
