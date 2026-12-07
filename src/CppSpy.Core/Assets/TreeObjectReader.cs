namespace CppSpy.Core.Assets;

public static class TreeObjectReader
{
    public static Result<AssetValue> Read(SerializedFile file, SerializedObject obj)
    {
        if (file.TypeTreeOf(obj) is not { } tree) return Result<AssetValue>.Fail("this object has no type tree in its file");
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return Result<AssetValue>.Fail(bytes.Error!);
        return TreeValueReader.Read(tree, bytes.Value!, file.BigEndian);
    }

    public static Result<string> Json(SerializedFile file, SerializedObject obj)
    {
        var value = Read(file, obj);
        return value.IsOk ? Result<string>.Ok(MonoBehaviourReader.WriteJson(value.Value!)) : Result<string>.Fail(value.Error!);
    }
}
