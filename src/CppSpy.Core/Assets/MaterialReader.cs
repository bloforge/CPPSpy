using System.Numerics;

namespace CppSpy.Core.Assets;

public static class MaterialReader
{
    public sealed record TexEnv(string Name, ObjectPointer Texture, Vector2 Scale, Vector2 Offset);

    public sealed record Info(
        string Name, ObjectPointer Shader, IReadOnlyList<string> Keywords, int RenderQueue,
        IReadOnlyList<TexEnv> Textures, IReadOnlyList<(string Name, int Value)> Ints,
        IReadOnlyList<(string Name, float Value)> Floats, IReadOnlyList<(string Name, Vector4 Color)> Colors);

    private const int PointerSize = 12;
    private const int TexEnvSize = 4 + PointerSize + 16;
    private const int StringSize = 4;
    private const int NamedIntSize = 8;
    private const int NamedFloatSize = 8;
    private const int NamedColorSize = 20;

    public static Result<Info> Read(SerializedFile file, SerializedObject obj)
    {
        var bytes = file.ObjectBytes(obj);
        if (!bytes.IsOk) return Result<Info>.Fail(bytes.Error!);
        if (TextureReader.ParseVersion(file.UnityVersion) is not { } version)
            return Result<Info>.Fail($"unity version {file.UnityVersion} is not recognised");
        return ParseFields(bytes.Value!, version, file.BigEndian);
    }

    internal static Result<Info> ParseFields(byte[] data, (int Major, int Minor) version, bool bigEndian)
    {
        try
        {
            return Result<Info>.Ok(ReadFields(new ByteCursor(data, 0, data.Length, bigEndian), version));
        }
        catch (AssetFormatException exception)
        {
            return Result<Info>.Fail(exception.Message);
        }
    }

    private static Info ReadFields(ByteCursor cursor, (int Major, int Minor) version)
    {
        string name = cursor.ReadLengthPrefixedString();
        var shader = ReadPointer(cursor);
        var keywords = new List<string>();
        if (AtLeast(version, 4, 1) && !AtLeast(version, 5, 0)) keywords = ReadStrings(cursor).ToList();
        if (AtLeast(version, 2021, 3))
        {
            keywords = ReadStrings(cursor).ToList();
            ReadStrings(cursor);
        }
        else if (AtLeast(version, 5, 0))
        {
            keywords = SplitKeywords(cursor.ReadLengthPrefixedString());
        }
        if (AtLeast(version, 5, 0)) cursor.ReadUInt32();
        if (AtLeast(version, 5, 6))
        {
            cursor.ReadBool();
            cursor.Align4();
        }
        int renderQueue = AtLeast(version, 4, 3) ? cursor.ReadInt32() : 0;
        if (AtLeast(version, 5, 1)) SkipStringPairs(cursor);
        if (AtLeast(version, 5, 6)) ReadStrings(cursor);

        var textures = ReadTexEnvs(cursor);
        List<(string Name, int Value)> ints = [];
        if (AtLeast(version, 2021, 1)) ints = ReadNamed(cursor, NamedIntSize, c => c.ReadInt32());
        var floats = ReadNamed(cursor, NamedFloatSize, c => BitConverter.Int32BitsToSingle(c.ReadInt32()));
        var colors = ReadNamed(cursor, NamedColorSize, c => new Vector4(ReadFloat(c), ReadFloat(c), ReadFloat(c), ReadFloat(c)));
        return new Info(name, shader, keywords, renderQueue, textures, ints, floats, colors);
    }

    private static bool AtLeast((int Major, int Minor) version, int major, int minor) =>
        version.Major > major || (version.Major == major && version.Minor >= minor);

    private static List<TexEnv> ReadTexEnvs(ByteCursor cursor)
    {
        int count = CheckedCount(cursor, TexEnvSize);
        var textures = new List<TexEnv>(count);
        for (int i = 0; i < count; i++)
        {
            string name = cursor.ReadLengthPrefixedString();
            var texture = ReadPointer(cursor);
            var scale = new Vector2(ReadFloat(cursor), ReadFloat(cursor));
            var offset = new Vector2(ReadFloat(cursor), ReadFloat(cursor));
            textures.Add(new TexEnv(name, texture, scale, offset));
        }
        return textures;
    }

    private static List<(string Name, T Value)> ReadNamed<T>(ByteCursor cursor, int recordSize, Func<ByteCursor, T> read)
    {
        int count = CheckedCount(cursor, recordSize);
        var values = new List<(string Name, T Value)>(count);
        for (int i = 0; i < count; i++)
        {
            string name = cursor.ReadLengthPrefixedString();
            values.Add((name, read(cursor)));
        }
        return values;
    }

    private static void SkipStringPairs(ByteCursor cursor)
    {
        int count = CheckedCount(cursor, StringSize * 2);
        for (int i = 0; i < count; i++)
        {
            cursor.ReadLengthPrefixedString();
            cursor.ReadLengthPrefixedString();
        }
    }

    private static List<string> ReadStrings(ByteCursor cursor)
    {
        int count = CheckedCount(cursor, StringSize);
        var values = new List<string>(count);
        for (int i = 0; i < count; i++) values.Add(cursor.ReadLengthPrefixedString());
        return values;
    }

    private static List<string> SplitKeywords(string text) =>
        text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();

    private static ObjectPointer ReadPointer(ByteCursor cursor)
    {
        int fileId = cursor.ReadInt32();
        return new ObjectPointer(fileId, cursor.ReadInt64());
    }

    private static float ReadFloat(ByteCursor cursor) => BitConverter.Int32BitsToSingle(cursor.ReadInt32());

    private static int CheckedCount(ByteCursor cursor, int minimumRecordSize)
    {
        int count = cursor.ReadInt32();
        if (count < 0 || (long)count * minimumRecordSize > cursor.Remaining)
            throw new AssetFormatException($"material property count {count} is out of range");
        return count;
    }
}
