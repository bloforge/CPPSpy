namespace CppSpy.Core.Assets;

public static class AnimationClipReader
{
    public sealed record Event(float Time, string FunctionName, string Data, int IntParameter, float FloatParameter);

    public sealed record Info(
        string Name, bool Legacy, bool Compressed, bool LoopTime, int WrapMode, float SampleRate, float Length,
        int RotationCurves, int CompressedRotationCurves, int EulerCurves, int PositionCurves, int ScaleCurves, int FloatCurves, int PPtrCurves,
        IReadOnlyList<string> Paths, IReadOnlyList<Event> Events);

    private const int XformSize = 40;
    private const int PointerSize = 12;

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

    private static Info ReadFields(ByteCursor c, (int Major, int Minor) v)
    {
        var paths = new SortedSet<string>(StringComparer.Ordinal);
        float maxTime = 0f;
        string name = c.ReadLengthPrefixedString();
        bool legacy;
        if (AtLeast(v, 5, 0)) legacy = c.ReadBool();
        else if (AtLeast(v, 4, 0)) legacy = c.ReadInt32() == 1;
        else legacy = true;
        bool compressed = c.ReadBool();
        if (AtLeast(v, 4, 3)) c.ReadBool();
        c.Align4();

        int rotation = CheckedCount(c, 4);
        for (int i = 0; i < rotation; i++) ReadCurve(c, v, 4, paths, ref maxTime);
        int compressedRotation = CheckedCount(c, 4);
        for (int i = 0; i < compressedRotation; i++) ReadCompressedCurve(c, paths);
        int euler = 0;
        if (AtLeast(v, 5, 3))
        {
            euler = CheckedCount(c, 4);
            for (int i = 0; i < euler; i++) ReadCurve(c, v, 3, paths, ref maxTime);
        }
        int position = CheckedCount(c, 4);
        for (int i = 0; i < position; i++) ReadCurve(c, v, 3, paths, ref maxTime);
        int scale = CheckedCount(c, 4);
        for (int i = 0; i < scale; i++) ReadCurve(c, v, 3, paths, ref maxTime);
        int floats = CheckedCount(c, 4);
        for (int i = 0; i < floats; i++) ReadFloatCurve(c, v, paths, ref maxTime);
        int pptr = 0;
        if (AtLeast(v, 4, 3))
        {
            pptr = CheckedCount(c, 4);
            for (int i = 0; i < pptr; i++) ReadPPtrCurve(c, paths);
        }

        float sampleRate = ReadFloat(c);
        int wrapMode = c.ReadInt32();
        if (AtLeast(v, 3, 4)) c.Skip(24);
        float startTime = 0f;
        float stopTime = 0f;
        bool loopTime = false;
        if (AtLeast(v, 4, 0))
        {
            c.ReadUInt32();
            (startTime, stopTime, loopTime) = ReadMuscleClip(c, v);
        }
        if (AtLeast(v, 4, 3)) ReadBindings(c, v);
        if (AtLeast(v, 2018, 3))
        {
            c.ReadBool();
            c.ReadBool();
            c.Align4();
        }

        var events = ReadEvents(c, v, ref maxTime);
        if (AtLeast(v, 2017, 0)) c.Align4();
        float length = Math.Max(maxTime, stopTime - startTime);
        return new Info(name, legacy, compressed, loopTime, wrapMode, sampleRate, length,
            rotation, compressedRotation, euler, position, scale, floats, pptr, paths.ToList(), events);
    }

    private static bool AtLeast((int Major, int Minor) version, int major, int minor) =>
        version.Major > major || (version.Major == major && version.Minor >= minor);

    private static float ReadFloat(ByteCursor c) => BitConverter.Int32BitsToSingle(c.ReadInt32());

    private static int CheckedCount(ByteCursor c, int minimumRecordSize)
    {
        int count = c.ReadInt32();
        if (count < 0 || (long)count * minimumRecordSize > c.Remaining)
            throw new AssetFormatException($"animation count {count} is out of range");
        return count;
    }

    private static void ReadCurve(ByteCursor c, (int Major, int Minor) v, int floats, ISet<string> paths, ref float maxTime)
    {
        ReadKeyframes(c, v, floats, ref maxTime);
        ReadCurveTail(c, v);
        paths.Add(c.ReadLengthPrefixedString());
    }

    private static void ReadFloatCurve(ByteCursor c, (int Major, int Minor) v, ISet<string> paths, ref float maxTime)
    {
        ReadKeyframes(c, v, 1, ref maxTime);
        ReadCurveTail(c, v);
        c.ReadLengthPrefixedString();
        paths.Add(c.ReadLengthPrefixedString());
        c.ReadInt32();
        c.Skip(PointerSize);
    }

    private static void ReadCurveTail(ByteCursor c, (int Major, int Minor) v)
    {
        c.ReadInt32();
        c.ReadInt32();
        if (AtLeast(v, 5, 3)) c.ReadInt32();
    }

    private static void ReadKeyframes(ByteCursor c, (int Major, int Minor) v, int floats, ref float maxTime)
    {
        bool weighted = AtLeast(v, 2018, 0);
        int size = 4 + 12 * floats + (weighted ? 4 + 8 * floats : 0);
        int count = CheckedCount(c, size);
        for (int i = 0; i < count; i++)
        {
            maxTime = Math.Max(maxTime, ReadFloat(c));
            c.Skip(12L * floats);
            if (weighted)
            {
                c.ReadInt32();
                c.Skip(8L * floats);
            }
        }
    }

    private static void ReadPPtrCurve(ByteCursor c, ISet<string> paths)
    {
        int count = CheckedCount(c, 4 + PointerSize);
        c.Skip((4L + PointerSize) * count);
        c.ReadLengthPrefixedString();
        paths.Add(c.ReadLengthPrefixedString());
        c.ReadInt32();
        c.Skip(PointerSize);
    }

    private static void ReadCompressedCurve(ByteCursor c, ISet<string> paths)
    {
        paths.Add(c.ReadLengthPrefixedString());
        ReadPackedInts(c);
        ReadPackedQuats(c);
        ReadPackedFloats(c);
        c.ReadInt32();
        c.ReadInt32();
    }

    private static void ReadPackedInts(ByteCursor c)
    {
        c.ReadUInt32();
        SkipBytes(c);
        c.ReadByte();
        c.Align4();
    }

    private static void ReadPackedQuats(ByteCursor c)
    {
        c.ReadUInt32();
        SkipBytes(c);
    }

    private static void ReadPackedFloats(ByteCursor c)
    {
        c.ReadUInt32();
        c.Skip(8);
        SkipBytes(c);
        c.ReadByte();
        c.Align4();
    }

    private static void SkipBytes(ByteCursor c)
    {
        int count = CheckedCount(c, 1);
        c.Skip(count);
        c.Align4();
    }

    private static (float Start, float Stop, bool LoopTime) ReadMuscleClip(ByteCursor c, (int Major, int Minor) v)
    {
        ReadHumanPose(c, v);
        c.Skip(XformSize);
        if (AtLeast(v, 5, 5)) c.Skip(XformSize);
        c.Skip(XformSize * 2);
        c.Skip(12);
        ReadClip(c, v);
        float start = ReadFloat(c);
        float stop = ReadFloat(c);
        c.Skip(16);
        SkipInt32Array(c);
        if (!AtLeast(v, 4, 3)) SkipInt32Array(c);
        int deltas = CheckedCount(c, 8);
        c.Skip(8L * deltas);
        if (AtLeast(v, 5, 3)) SkipFloatArray(c);
        c.ReadBool();
        bool loopTime = AtLeast(v, 4, 3) && c.ReadBool();
        c.Skip(4);
        if (AtLeast(v, 5, 5)) c.ReadBool();
        c.Skip(4);
        c.Align4();
        return (start, stop, loopTime);
    }

    private static void SkipInt32Array(ByteCursor c)
    {
        int count = CheckedCount(c, 4);
        c.Skip(4L * count);
    }

    private static void SkipFloatArray(ByteCursor c)
    {
        int count = CheckedCount(c, 4);
        c.Skip(4L * count);
    }

    private static void ReadHumanPose(ByteCursor c, (int Major, int Minor) v)
    {
        c.Skip(XformSize);
        c.Skip(12 + 16);
        int goals = CheckedCount(c, XformSize);
        for (int i = 0; i < goals; i++)
        {
            c.Skip(XformSize + 8);
            c.Skip(AtLeast(v, 5, 4) ? 12 : 16);
            c.Skip(4);
        }
        for (int hand = 0; hand < 2; hand++)
        {
            c.Skip(XformSize);
            SkipFloatArray(c);
            c.Skip(16);
        }
        SkipFloatArray(c);
        if (AtLeast(v, 5, 2))
        {
            int count = CheckedCount(c, 12);
            c.Skip(12L * count);
        }
    }

    private static void ReadClip(ByteCursor c, (int Major, int Minor) v)
    {
        SkipInt32Array(c);
        c.ReadUInt32();
        c.ReadInt32();
        c.ReadUInt32();
        c.Skip(8);
        SkipFloatArray(c);
        if (AtLeast(v, 4, 3)) SkipFloatArray(c);
        if (!AtLeast(v, 2018, 3))
        {
            int bindings = CheckedCount(c, 12);
            for (int i = 0; i < bindings; i++)
            {
                c.ReadUInt32();
                if (!AtLeast(v, 5, 5)) c.ReadUInt32();
                c.ReadUInt32();
                c.ReadUInt32();
            }
        }
    }

    private static void ReadBindings(ByteCursor c, (int Major, int Minor) v)
    {
        int count = CheckedCount(c, 4 + 4 + PointerSize + 4);
        for (int i = 0; i < count; i++)
        {
            c.ReadUInt32();
            c.ReadUInt32();
            c.Skip(PointerSize);
            c.Skip(AtLeast(v, 5, 6) ? 4 : 2);
            c.ReadByte();
            c.ReadByte();
            if (AtLeast(v, 2022, 1)) c.ReadByte();
            c.Align4();
        }
        int mappings = CheckedCount(c, PointerSize);
        c.Skip((long)PointerSize * mappings);
    }

    private static List<Event> ReadEvents(ByteCursor c, (int Major, int Minor) v, ref float maxTime)
    {
        int count = CheckedCount(c, 4 + 4 + 4 + PointerSize + 4 + 4 + 4);
        var events = new List<Event>(count);
        for (int i = 0; i < count; i++)
        {
            float time = ReadFloat(c);
            string function = c.ReadLengthPrefixedString();
            string data = c.ReadLengthPrefixedString();
            c.Skip(PointerSize);
            float floatParameter = ReadFloat(c);
            int intParameter = AtLeast(v, 3, 0) ? c.ReadInt32() : 0;
            c.ReadInt32();
            maxTime = Math.Max(maxTime, time);
            events.Add(new Event(time, function, data, intParameter, floatParameter));
        }
        return events;
    }
}
