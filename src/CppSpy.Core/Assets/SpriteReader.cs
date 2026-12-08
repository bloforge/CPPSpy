namespace CppSpy.Core.Assets;

public static class SpriteReader
{
    private const int MinimumMajorVersion = 2018;
    private const int TrailerMajorVersion = 6000;
    private const int SubMeshSize = 48;
    private const int PointerSize = 12;
    private const int MatrixSize = 64;
    private const int ChannelSize = 4;
    private const int VectorSize = 8;

    public static Result<SpriteInfo> Read(byte[] bytes, string unityVersion, bool bigEndian)
    {
        if (TextureReader.ParseVersion(unityVersion) is not { } version)
            return Result<SpriteInfo>.Fail($"unity version {unityVersion} is not recognised");
        if (version.Major < MinimumMajorVersion)
            return Result<SpriteInfo>.Fail($"sprites from unity {unityVersion} are not supported");
        try
        {
            var cursor = new ByteCursor(bytes, 0, bytes.Length, bigEndian);
            var sprite = ReadFields(cursor);
            if (version.Major >= TrailerMajorVersion) cursor.Skip(4);
            if (cursor.Remaining != 0) return Result<SpriteInfo>.Fail($"sprite layout leaves {cursor.Remaining} bytes unread");
            return Result<SpriteInfo>.Ok(sprite);
        }
        catch (AssetFormatException exception)
        {
            return Result<SpriteInfo>.Fail(exception.Message);
        }
    }

    private static SpriteInfo ReadFields(ByteCursor cursor)
    {
        string name = cursor.ReadLengthPrefixedString();
        var rect = ReadRect(cursor);
        ReadFloats(cursor, 2);
        ReadFloats(cursor, 4);
        float pixelsToUnits = ReadFloat(cursor);
        var pivot = ReadVector(cursor);
        cursor.ReadInt32();
        cursor.ReadBool();
        cursor.Align4();
        cursor.Skip(24);
        SkipStrings(cursor, withPointers: false);
        cursor.Skip(PointerSize);
        var texture = ReadPointer(cursor);
        cursor.Skip(PointerSize);
        SkipStrings(cursor, withPointers: true);
        cursor.Skip((long)CountOf(cursor, SubMeshSize) * SubMeshSize);
        SkipBlock(cursor, 1);
        cursor.ReadInt32();
        SkipBlock(cursor, ChannelSize);
        SkipBlock(cursor, 1);
        SkipBlock(cursor, MatrixSize);
        var textureRect = ReadRect(cursor);
        ReadFloats(cursor, 2);
        ReadFloats(cursor, 2);
        uint settings = cursor.ReadUInt32();
        ReadFloats(cursor, 4);
        ReadFloat(cursor);
        var outline = ReadPolygons(cursor);
        ReadPolygons(cursor);
        return new SpriteInfo(name, rect, textureRect, pixelsToUnits, pivot, settings, texture, outline);
    }

    private static (float X, float Y, float Width, float Height) ReadRect(ByteCursor cursor)
    {
        var values = ReadFloats(cursor, 4);
        return (values[0], values[1], values[2], values[3]);
    }

    private static (float X, float Y) ReadVector(ByteCursor cursor)
    {
        var values = ReadFloats(cursor, 2);
        return (values[0], values[1]);
    }

    private static float[] ReadFloats(ByteCursor cursor, int count)
    {
        var values = new float[count];
        for (int i = 0; i < count; i++) values[i] = ReadFloat(cursor);
        return values;
    }

    private static float ReadFloat(ByteCursor cursor) => BitConverter.Int32BitsToSingle(cursor.ReadInt32());

    private static ObjectPointer ReadPointer(ByteCursor cursor)
    {
        int fileId = cursor.ReadInt32();
        long pathId = cursor.ReadInt64();
        return new ObjectPointer(fileId, pathId);
    }

    private static void SkipStrings(ByteCursor cursor, bool withPointers)
    {
        int count = CountOf(cursor, 4);
        for (int i = 0; i < count; i++)
        {
            cursor.ReadLengthPrefixedString();
            if (withPointers) cursor.Skip(PointerSize);
        }
    }

    private static void SkipBlock(ByteCursor cursor, int elementSize)
    {
        int count = CountOf(cursor, elementSize);
        cursor.Skip((long)count * elementSize);
        cursor.Align4();
    }

    private static IReadOnlyList<IReadOnlyList<(float X, float Y)>> ReadPolygons(ByteCursor cursor)
    {
        int polygons = CountOf(cursor, 4);
        var result = new List<IReadOnlyList<(float X, float Y)>>(polygons);
        for (int i = 0; i < polygons; i++)
        {
            int points = CountOf(cursor, VectorSize);
            var polygon = new List<(float X, float Y)>(points);
            for (int j = 0; j < points; j++) polygon.Add(ReadVector(cursor));
            result.Add(polygon);
        }
        return result;
    }

    private static int CountOf(ByteCursor cursor, int elementSize)
    {
        int count = cursor.ReadInt32();
        if (count < 0) throw new AssetFormatException("sprite array count is negative");
        cursor.Need((long)count * elementSize);
        return count;
    }
}
