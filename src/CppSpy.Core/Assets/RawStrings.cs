using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Assets;

public static class RawStrings
{
    public const int MinLength = 4;
    public const int MaxLength = 4096;

    public static List<string> Find(ReadOnlySpan<byte> data, bool bigEndian)
    {
        var found = new List<string>();
        for (int at = 0; at + 4 <= data.Length; at += 4)
        {
            int length = bigEndian
                ? BinaryPrimitives.ReadInt32BigEndian(data.Slice(at, 4))
                : BinaryPrimitives.ReadInt32LittleEndian(data.Slice(at, 4));
            if (length < MinLength || length > MaxLength || length > data.Length - at - 4) continue;
            int end = at + 4 + length;
            int padded = (end + 3) & ~3;
            if (padded > data.Length || !IsPadding(data, end, padded)) continue;
            var body = data.Slice(at + 4, length);
            if (!IsReadable(body)) continue;
            found.Add(Encoding.ASCII.GetString(body));
            at = padded - 4;
        }
        return found;
    }

    private static bool IsPadding(ReadOnlySpan<byte> data, int from, int to)
    {
        for (int i = from; i < to; i++)
            if (data[i] != 0) return false;
        return true;
    }

    private static bool IsReadable(ReadOnlySpan<byte> body)
    {
        int letters = 0;
        foreach (byte b in body)
        {
            if (b is >= (byte)'a' and <= (byte)'z' or >= (byte)'A' and <= (byte)'Z') letters++;
            else if (b is not ((>= 0x20 and < 0x7F) or (byte)'\n' or (byte)'\t' or (byte)'\r')) return false;
        }
        return letters * 2 >= body.Length;
    }
}
