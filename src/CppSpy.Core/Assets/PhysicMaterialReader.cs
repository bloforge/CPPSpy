namespace CppSpy.Core.Assets;

public static class PhysicMaterialReader
{
    public sealed record Info(string Name, float DynamicFriction, float StaticFriction, float Bounciness, int FrictionCombine, int BounceCombine);

    public static Result<Info> Read(SerializedFile file, SerializedObject obj)
    {
        var bytes = file.ObjectBytes(obj);
        return bytes.IsOk ? ParseFields(bytes.Value!, file.BigEndian) : Result<Info>.Fail(bytes.Error!);
    }

    internal static Result<Info> ParseFields(byte[] data, bool bigEndian)
    {
        try
        {
            var cursor = new ByteCursor(data, 0, data.Length, bigEndian);
            string name = cursor.ReadLengthPrefixedString();
            float dynamic = BitConverter.Int32BitsToSingle(cursor.ReadInt32());
            float staticFriction = BitConverter.Int32BitsToSingle(cursor.ReadInt32());
            float bounciness = BitConverter.Int32BitsToSingle(cursor.ReadInt32());
            int frictionCombine = cursor.ReadInt32();
            int bounceCombine = cursor.ReadInt32();
            if (cursor.Remaining != 0) return Result<Info>.Fail("physic material has bytes after its fields");
            return Result<Info>.Ok(new Info(name, dynamic, staticFriction, bounciness, frictionCombine, bounceCombine));
        }
        catch (AssetFormatException exception)
        {
            return Result<Info>.Fail(exception.Message);
        }
    }
}
