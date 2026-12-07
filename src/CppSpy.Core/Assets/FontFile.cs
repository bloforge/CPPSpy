using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

public static class FontFile
{
    private const int DirectoryHeaderSize = 12;
    private const int RecordSize = 16;
    private const int MaxTables = 256;
    private static readonly byte[] TrueTypeTag = [0x00, 0x01, 0x00, 0x00];
    private static readonly byte[] TrueTypeNamedTag = "true"u8.ToArray();
    private static readonly byte[] OpenTypeTag = "OTTO"u8.ToArray();
    private static readonly byte[] CollectionTag = "ttcf"u8.ToArray();

    public static Result<byte[]> Extract(byte[] objectBytes)
    {
        for (int at = 0; at + DirectoryHeaderSize <= objectBytes.Length; at++)
        {
            if (!StartsWithFontTag(objectBytes, at)) continue;
            int end = End(objectBytes, at, at, objectBytes.Length, 0);
            if (end > 0) return Result<byte[]>.Ok(objectBytes.AsSpan(at, end - at).ToArray());
        }
        return Result<byte[]>.Fail("font has no embedded TrueType or OpenType data");
    }

    public static string Extension(byte[] font)
    {
        if (font.AsSpan().StartsWith(OpenTypeTag)) return ".otf";
        if (font.AsSpan().StartsWith(CollectionTag)) return ".ttc";
        return ".ttf";
    }

    private static bool StartsWithFontTag(byte[] data, int at)
    {
        var span = data.AsSpan(at, 4);
        return span.SequenceEqual(TrueTypeTag) || span.SequenceEqual(TrueTypeNamedTag) || span.SequenceEqual(OpenTypeTag) || span.SequenceEqual(CollectionTag);
    }

    private static int End(byte[] data, int at, int origin, int limit, int depth)
    {
        if (depth > 1 || at + DirectoryHeaderSize > limit) return -1;
        if (CollectionTag.AsSpan().SequenceEqual(data.AsSpan(at, 4)))
        {
            if (depth != 0 || at + 12 > limit) return -1;
            uint fonts = U32(data, at + 8);
            if (fonts == 0 || fonts > MaxTables || at + 12 + 4L * fonts > limit) return -1;
            long end = 12 + 4L * fonts + at;
            for (int i = 0; i < fonts; i++)
            {
                long child = origin + U32(data, at + 12 + 4 * i);
                if (child < 0 || child + DirectoryHeaderSize > limit) return -1;
                int childEnd = End(data, (int)child, origin, limit, depth + 1);
                if (childEnd < 0) return -1;
                end = Math.Max(end, childEnd);
            }
            return end <= limit ? (int)end : -1;
        }
        int tables = U16(data, at + 4);
        if (tables < 1 || tables > MaxTables) return -1;
        int power = 1;
        int log = 0;
        while (power * 2 <= tables)
        {
            power *= 2;
            log++;
        }
        if (U16(data, at + 6) != power * 16 || U16(data, at + 8) != log || U16(data, at + 10) != tables * 16 - power * 16) return -1;
        long directoryEnd = at + DirectoryHeaderSize + (long)tables * RecordSize;
        if (directoryEnd > limit) return -1;
        long end2 = directoryEnd;
        for (int i = 0; i < tables; i++)
        {
            int record = at + DirectoryHeaderSize + i * RecordSize;
            if (!IsTag(data, record)) return -1;
            long offset = origin + (long)U32(data, record + 8);
            long tableLength = U32(data, record + 12);
            if (offset < directoryEnd || offset + tableLength > limit) return -1;
            end2 = Math.Max(end2, offset + tableLength);
        }
        long padded = origin + ((end2 - origin + 3) & ~3L);
        return padded <= limit ? (int)padded : -1;
    }

    private static bool IsTag(byte[] data, int at)
    {
        for (int i = 0; i < 4; i++)
            if (data[at + i] is < 0x20 or > 0x7E) return false;
        return true;
    }

    private static int U16(byte[] data, int at) => BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(at, 2));

    private static uint U32(byte[] data, int at) => BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(at, 4));
}
