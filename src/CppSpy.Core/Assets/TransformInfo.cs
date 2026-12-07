using System.Numerics;

namespace CppSpy.Core.Assets;

public sealed record ObjectPointer(int FileId, long PathId)
{
    public bool IsLocal => FileId == 0 && PathId != 0;
}

public sealed record TransformInfo(ObjectPointer GameObject, Quaternion LocalRotation, Vector3 LocalPosition, Vector3 LocalScale,
    IReadOnlyList<ObjectPointer> Children, ObjectPointer Father)
{
    private const int PointerSize = 12;

    public static Result<TransformInfo> Read(byte[] data, bool bigEndian)
    {
        try
        {
            var cursor = new ByteCursor(data, 0, data.Length, bigEndian);
            var gameObject = ReadPointer(cursor);
            var rotation = new Quaternion(ReadFloat(cursor), ReadFloat(cursor), ReadFloat(cursor), ReadFloat(cursor));
            var position = new Vector3(ReadFloat(cursor), ReadFloat(cursor), ReadFloat(cursor));
            var scale = new Vector3(ReadFloat(cursor), ReadFloat(cursor), ReadFloat(cursor));
            int count = cursor.ReadInt32();
            if (count < 0 || (long)count * PointerSize > cursor.Remaining) return Result<TransformInfo>.Fail("transform child count is out of range");
            var children = new List<ObjectPointer>(count);
            for (int i = 0; i < count; i++) children.Add(ReadPointer(cursor));
            var father = ReadPointer(cursor);
            return Result<TransformInfo>.Ok(new TransformInfo(gameObject, rotation, position, scale, children, father));
        }
        catch (AssetFormatException exception)
        {
            return Result<TransformInfo>.Fail(exception.Message);
        }
    }

    private static ObjectPointer ReadPointer(ByteCursor cursor)
    {
        int fileId = cursor.ReadInt32();
        return new ObjectPointer(fileId, cursor.ReadInt64());
    }

    private static float ReadFloat(ByteCursor cursor) => BitConverter.UInt32BitsToSingle(cursor.ReadUInt32());
}
