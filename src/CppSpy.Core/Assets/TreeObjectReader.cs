namespace CppSpy.Core.Assets;

public static class TreeObjectReader
{
    public static Result<AssetValue> Read(SerializedFile file, SerializedObject obj)
    {
        var stored = file.TypeTreeOf(obj);
        var tree = stored ?? NativeLayouts.TreeFor(obj.ClassId, file.UnityVersion);
        if (tree is null) return Result<AssetValue>.Fail("this object has no type tree in its file and no built-in layout for its class and version");
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return Result<AssetValue>.Fail(bytes.Error!);
        var value = TreeValueReader.Read(tree, bytes.Value!, file.BigEndian);
        if (stored is not null || !value.IsOk) return value;
        var mismatch = value.Value!.Notes?.FirstOrDefault();
        return mismatch is null ? value : Result<AssetValue>.Fail($"built-in layout does not match this object: {mismatch}");
    }

    public static Result<string> Json(SerializedFile file, SerializedObject obj)
    {
        var value = Read(file, obj);
        return value.IsOk ? Result<string>.Ok(MonoBehaviourReader.WriteJson(value.Value!)) : Result<string>.Fail(value.Error!);
    }
}
