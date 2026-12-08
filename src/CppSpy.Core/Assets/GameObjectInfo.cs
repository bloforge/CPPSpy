namespace CppSpy.Core.Assets;

public sealed record GameObjectInfo(int Layer, string Name, ushort Tag, bool IsActive, IReadOnlyList<ObjectPointer> Components)
{
    private const int PointerSize = 12;

    public static Result<GameObjectInfo> Read(byte[] data, bool bigEndian)
    {
        try
        {
            var cursor = new ByteCursor(data, 0, data.Length, bigEndian);
            int count = cursor.ReadInt32();
            if (count < 0 || (long)count * PointerSize > cursor.Remaining) return Result<GameObjectInfo>.Fail("component count is out of range");
            var components = new List<ObjectPointer>(count);
            for (int i = 0; i < count; i++) components.Add(ReadPointer(cursor));
            int layer = cursor.ReadInt32();
            string name = cursor.ReadLengthPrefixedString();
            ushort tag = cursor.ReadUInt16();
            bool active = cursor.ReadBool();
            return Result<GameObjectInfo>.Ok(new GameObjectInfo(layer, name, tag, active, components));
        }
        catch (AssetFormatException exception)
        {
            return Result<GameObjectInfo>.Fail(exception.Message);
        }
    }

    private static ObjectPointer ReadPointer(ByteCursor cursor)
    {
        int fileId = cursor.ReadInt32();
        return new ObjectPointer(fileId, cursor.ReadInt64());
    }
}
