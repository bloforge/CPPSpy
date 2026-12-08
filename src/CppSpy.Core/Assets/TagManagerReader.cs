namespace CppSpy.Core.Assets;

public static class TagManagerReader
{
    public sealed record Info(IReadOnlyList<string> Tags, IReadOnlyList<string> Layers, IReadOnlyList<string> SortingLayers, IReadOnlyList<string> RenderingLayers);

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
            var cursor = new ByteCursor(data, 0, data.Length, bigEndian);
            var tags = ReadStrings(cursor);
            var layers = ReadStrings(cursor);
            var sorting = new List<string>();
            int sortingCount = CheckedCount(cursor, 8);
            for (int i = 0; i < sortingCount; i++)
            {
                sorting.Add(cursor.ReadLengthPrefixedString());
                cursor.ReadUInt32();
            }
            var rendering = version.Major >= 6000 ? ReadStrings(cursor) : [];
            if (cursor.Remaining != 0) return Result<Info>.Fail("tag manager has bytes after its layers");
            return Result<Info>.Ok(new Info(tags, layers, sorting, rendering));
        }
        catch (AssetFormatException exception)
        {
            return Result<Info>.Fail(exception.Message);
        }
    }

    private static List<string> ReadStrings(ByteCursor cursor)
    {
        int count = CheckedCount(cursor, 4);
        var values = new List<string>(count);
        for (int i = 0; i < count; i++) values.Add(cursor.ReadLengthPrefixedString());
        return values;
    }

    private static int CheckedCount(ByteCursor cursor, int minimumRecordSize)
    {
        int count = cursor.ReadInt32();
        if (count < 0 || (long)count * minimumRecordSize > cursor.Remaining)
            throw new AssetFormatException($"tag manager count {count} is out of range");
        return count;
    }
}
