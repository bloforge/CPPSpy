namespace CppSpy.Core.Assets;

public static class ObjectReferences
{
    private const int GameObjectClassId = 1;
    private const int TransformClassId = 4;
    private const int MonoBehaviourClassId = 114;
    private const int RectTransformClassId = 224;
    private const int PointerSize = 12;

    public static IReadOnlyList<SerializedObject> Referrers(SerializedFile file, long pathId, CancellationToken token = default)
    {
        var referrers = new List<SerializedObject>();
        foreach (var obj in file.Objects)
        {
            token.ThrowIfCancellationRequested();
            if (obj.PathId == pathId) continue;
            if (Outgoing(file, obj).Any(pointer => pointer.FileId == 0 && pointer.PathId == pathId)) referrers.Add(obj);
        }
        return referrers;
    }

    internal static IReadOnlyList<ObjectPointer> Outgoing(SerializedFile file, SerializedObject obj)
    {
        if (obj.ClassId is not (GameObjectClassId or TransformClassId or RectTransformClassId or MonoBehaviourClassId)) return [];
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return [];
        return obj.ClassId switch
        {
            GameObjectClassId => GameObjectComponents(bytes.Value!, file.BigEndian),
            MonoBehaviourClassId => MonoBehaviourGameObject(bytes.Value!, file.BigEndian),
            _ => TransformLinks(bytes.Value!, file.BigEndian),
        };
    }

    private static IReadOnlyList<ObjectPointer> TransformLinks(byte[] bytes, bool bigEndian)
    {
        var info = TransformInfo.Read(bytes, bigEndian);
        if (!info.IsOk) return [];
        var transform = info.Value!;
        var links = new List<ObjectPointer> { transform.GameObject, transform.Father };
        links.AddRange(transform.Children);
        return links;
    }

    private static IReadOnlyList<ObjectPointer> GameObjectComponents(byte[] bytes, bool bigEndian)
    {
        try
        {
            var cursor = new ByteCursor(bytes, 0, bytes.Length, bigEndian);
            int count = cursor.ReadInt32();
            if (count < 0 || (long)count * PointerSize > cursor.Remaining) return [];
            var components = new List<ObjectPointer>(count);
            for (int i = 0; i < count; i++) components.Add(ReadPointer(cursor));
            return components;
        }
        catch (AssetFormatException)
        {
            return [];
        }
    }

    private static IReadOnlyList<ObjectPointer> MonoBehaviourGameObject(byte[] bytes, bool bigEndian)
    {
        try
        {
            return [ReadPointer(new ByteCursor(bytes, 0, bytes.Length, bigEndian))];
        }
        catch (AssetFormatException)
        {
            return [];
        }
    }

    private static ObjectPointer ReadPointer(ByteCursor cursor)
    {
        int fileId = cursor.ReadInt32();
        return new ObjectPointer(fileId, cursor.ReadInt64());
    }
}
