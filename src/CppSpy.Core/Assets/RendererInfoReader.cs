namespace CppSpy.Core.Assets;

public static class RendererInfoReader
{
    public sealed record Info(ObjectPointer GameObject, bool Skinned, IReadOnlyList<ObjectPointer> Materials, ObjectPointer? Mesh, IReadOnlyList<ObjectPointer> Bones, ObjectPointer? RootBone);

    public const int MeshRendererClassId = 23;
    public const int SkinnedMeshRendererClassId = 137;
    public const int MeshFilterClassId = 33;

    private const int PointerSize = 12;
    private const int RendererHeadSize = 4 + 4 + 4 + 4 + 4 + 4 + 32;
    private const int MeshRendererTailSize = 72;
    private const int SkinnedTailSize = 48;
    private const int SkinnedBoolsAndAlign = 4;
    private const int AabbSize = 24;

    public static Result<Info> Read(SerializedFile file, SerializedObject obj)
    {
        if (obj.ClassId is not (MeshRendererClassId or SkinnedMeshRendererClassId)) return Result<Info>.Fail("object is not a renderer");
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return Result<Info>.Fail(bytes.Error!);
        var (major, _) = MeshReader.UnityVersion(file.UnityVersion);
        if (major < 2018) return Result<Info>.Fail($"renderers from unity {major} are not supported, only unity 2018 and later");
        return ParseFields(bytes.Value!, obj.ClassId == SkinnedMeshRendererClassId, major, file.BigEndian);
    }

    public static Result<(ObjectPointer GameObject, ObjectPointer Mesh)> ReadMeshFilter(SerializedFile file, SerializedObject obj)
    {
        if (obj.ClassId != MeshFilterClassId) return Result<(ObjectPointer, ObjectPointer)>.Fail("object is not a MeshFilter");
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return Result<(ObjectPointer, ObjectPointer)>.Fail(bytes.Error!);
        try
        {
            var c = new ByteCursor(bytes.Value!, 0, bytes.Value!.Length, file.BigEndian);
            var gameObject = ReadPointer(c);
            return Result<(ObjectPointer, ObjectPointer)>.Ok((gameObject, ReadPointer(c)));
        }
        catch (AssetFormatException exception)
        {
            return Result<(ObjectPointer, ObjectPointer)>.Fail(exception.Message);
        }
    }

    internal static Result<Info> ParseFields(byte[] data, bool skinned, int major, bool bigEndian)
    {
        try
        {
            var c = new ByteCursor(data, 0, data.Length, bigEndian);
            var gameObject = ReadPointer(c);
            c.Skip(RendererHeadSize + (major >= 6000 ? 4 : 0));
            var materials = ReadPointers(c);
            if (!skinned)
            {
                c.Skip(MeshRendererTailSize);
                return Result<Info>.Ok(new Info(gameObject, false, materials, null, [], null));
            }
            c.Skip(SkinnedTailSize);
            c.ReadInt32();
            c.Skip(SkinnedBoolsAndAlign);
            var mesh = ReadPointer(c);
            var bones = ReadPointers(c);
            int blendShapes = Count(c, 4);
            c.Skip(4L * blendShapes);
            var root = ReadPointer(c);
            c.Skip(AabbSize);
            c.ReadBool();
            c.Align4();
            return Result<Info>.Ok(new Info(gameObject, true, materials, mesh, bones, root));
        }
        catch (AssetFormatException exception)
        {
            return Result<Info>.Fail(exception.Message);
        }
    }

    private static List<ObjectPointer> ReadPointers(ByteCursor c)
    {
        int count = Count(c, PointerSize);
        var pointers = new List<ObjectPointer>(count);
        for (int i = 0; i < count; i++) pointers.Add(ReadPointer(c));
        return pointers;
    }

    private static ObjectPointer ReadPointer(ByteCursor c)
    {
        int fileId = c.ReadInt32();
        return new ObjectPointer(fileId, c.ReadInt64());
    }

    private static int Count(ByteCursor c, long elementSize)
    {
        int count = c.ReadInt32();
        if (count < 0 || count * elementSize > c.Remaining) throw new AssetFormatException("renderer array count is out of range");
        return count;
    }
}
