namespace CppSpy.Core.Assets;

public static class GltfSceneRoots
{
    private const int GameObjectClassId = 1;
    private const int TransformClassId = 4;
    private const int RectTransformClassId = 224;

    public static IReadOnlyList<AssetRow> Of(SerializedFile file, string fileName)
    {
        var roots = new List<AssetRow>();
        foreach (var obj in file.Objects)
        {
            if (obj.ClassId is not (TransformClassId or RectTransformClassId)) continue;
            var bytes = file.ObjectBytes(obj);
            if (!bytes.IsOk) continue;
            var info = TransformInfo.Read(bytes.Value!, file.BigEndian);
            if (!info.IsOk || info.Value!.Father.PathId != 0) continue;
            var gameObject = info.Value.GameObject;
            if (!gameObject.IsLocal || !file.ObjectsByPathId.TryGetValue(gameObject.PathId, out var target) || target.ClassId != GameObjectClassId) continue;
            roots.Add(new AssetRow(fileName, file, target, "GameObject", file.ObjectName(target)));
        }
        return roots.OrderBy(row => row.Object.PathId).ToList();
    }
}
