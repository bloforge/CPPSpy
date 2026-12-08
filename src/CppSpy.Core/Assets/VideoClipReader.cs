using System.Text;

namespace CppSpy.Core.Assets;

public static class VideoClipReader
{
    public sealed record Info(
        string Name, string OriginalPath, uint ProxyWidth, uint ProxyHeight, uint Width, uint Height,
        uint PixelAspectNumerator, uint PixelAspectDenominator, double FrameRate, ulong FrameCount, int Format,
        IReadOnlyList<ushort> AudioChannels, IReadOnlyList<uint> AudioSampleRates, IReadOnlyList<string> AudioLanguages,
        string Source, long Offset, long Size, byte[]? Inline, bool HasSplitAlpha, bool Srgb);

    private const int MaxArrayItems = 1 << 16;
    private const int PPtrSize = 12;

    public static Result<Info> Read(SerializedFile file, SerializedObject obj)
    {
        var bytes = file.ObjectBytes(obj);
        return bytes.IsOk ? ParseFields(bytes.Value!, file.BigEndian, file.UnityVersion) : Result<Info>.Fail(bytes.Error!);
    }

    internal static Result<Info> ParseFields(byte[] objectBytes, bool bigEndian, string unityVersion)
    {
        if (!TryParseVersion(unityVersion, out int major, out int minor))
            return Result<Info>.Fail("video clip unity version is not known");
        try
        {
            var cursor = new ByteCursor(objectBytes, 0, objectBytes.Length, bigEndian);
            string name = cursor.ReadLengthPrefixedString();
            string originalPath = cursor.ReadLengthPrefixedString();
            uint proxyWidth = cursor.ReadUInt32();
            uint proxyHeight = cursor.ReadUInt32();
            uint width = cursor.ReadUInt32();
            uint height = cursor.ReadUInt32();
            uint aspectNumerator = 1;
            uint aspectDenominator = 1;
            if (major > 2017 || (major == 2017 && minor >= 2))
            {
                aspectNumerator = cursor.ReadUInt32();
                aspectDenominator = cursor.ReadUInt32();
            }
            double frameRate = BitConverter.Int64BitsToDouble(cursor.ReadInt64());
            ulong frameCount = cursor.ReadUInt64();
            int format = cursor.ReadInt32();
            var channels = ReadArray(cursor, 2, c => c.ReadUInt16());
            cursor.Align4();
            var sampleRates = ReadArray(cursor, 4, c => c.ReadUInt32());
            var languages = ReadArray(cursor, 4, c => c.ReadLengthPrefixedString());
            if (major >= 2020)
            {
                int shaders = CheckedCount(cursor, PPtrSize);
                cursor.Skip((long)shaders * PPtrSize);
            }
            string source = cursor.ReadLengthPrefixedString();
            long offset = cursor.ReadInt64();
            long size = cursor.ReadInt64();
            bool splitAlpha = cursor.ReadBool();
            bool srgb = major >= 2020 && cursor.ReadBool();
            byte[]? inline = null;
            if (source.Length == 0)
            {
                if (size < 0 || size > cursor.Remaining) return Result<Info>.Fail("inline video data is out of range of its object");
                inline = cursor.ReadBytes(size);
            }
            if (cursor.Remaining != 0) return Result<Info>.Fail("video clip has bytes past its fields");
            return Result<Info>.Ok(new Info(name, originalPath, proxyWidth, proxyHeight, width, height, aspectNumerator, aspectDenominator,
                frameRate, frameCount, format, channels, sampleRates, languages, source, offset, size, inline, splitAlpha, srgb));
        }
        catch (AssetFormatException exception)
        {
            return Result<Info>.Fail(exception.Message);
        }
    }

    private static IReadOnlyList<T> ReadArray<T>(ByteCursor cursor, int itemSize, Func<ByteCursor, T> read)
    {
        int count = CheckedCount(cursor, itemSize);
        var items = new T[count];
        for (int i = 0; i < count; i++) items[i] = read(cursor);
        return items;
    }

    private static int CheckedCount(ByteCursor cursor, int minimumItemSize)
    {
        int count = cursor.ReadInt32();
        if (count < 0 || count > MaxArrayItems || (long)count * minimumItemSize > cursor.Remaining)
            throw new AssetFormatException("video clip array length is out of range");
        return count;
    }

    private static bool TryParseVersion(string unityVersion, out int major, out int minor)
    {
        major = 0;
        minor = 0;
        var parts = unityVersion.Split('.');
        return parts.Length >= 2 && int.TryParse(parts[0], out major) && int.TryParse(parts[1], out minor) && major > 0;
    }

    public static Result<byte[]> Payload(Info info, IReadOnlyDictionary<string, StreamSource> streams)
    {
        if (info.Inline is { } inline) return Result<byte[]>.Ok(inline);
        return StreamSource.Read(streams, info.Source, info.Offset, info.Size, "video");
    }

    public static string ContainerExtension(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 12 && data[4] == 'f' && data[5] == 't' && data[6] == 'y' && data[7] == 'p') return Encoding.ASCII.GetString(data[8..12]) == "qt  " ? ".mov" : ".mp4";
        if (data.Length >= 4 && data[0] == 0x1A && data[1] == 0x45 && data[2] == 0xDF && data[3] == 0xA3) return ".webm";
        if (data.Length >= 4 && Encoding.ASCII.GetString(data[..4]) == "OggS") return ".ogv";
        return ".bin";
    }
}
