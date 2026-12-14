using System.Globalization;
using System.Text;

namespace CppSpy.Core.Assets;

internal static class ByteSearch
{
    private const int SnippetRadius = 40;

    public static Result<byte[]> ParseHex(string text)
    {
        var digits = new StringBuilder();
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c) || c == ',') continue;
            if (!Uri.IsHexDigit(c)) return Result<byte[]>.Fail("hex pattern has a character that is not a hex digit");
            digits.Append(c);
        }
        if (digits.Length == 0) return Result<byte[]>.Fail("hex pattern is empty");
        if (digits.Length % 2 != 0) return Result<byte[]>.Fail("hex pattern has an odd number of digits");
        byte[] bytes = new byte[digits.Length / 2];
        for (int i = 0; i < bytes.Length; i++)
            bytes[i] = byte.Parse(digits.ToString(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Result<byte[]>.Ok(bytes);
    }

    public static int IndexOf(ReadOnlySpan<byte> haystack, ReadOnlySpan<byte> needle, bool ignoreCase)
    {
        if (needle.Length == 0 || haystack.Length < needle.Length) return -1;
        if (!ignoreCase) return haystack.IndexOf(needle);
        int last = haystack.Length - needle.Length;
        byte lower = AsciiLower(needle[0]);
        byte upper = lower is >= (byte)'a' and <= (byte)'z' ? (byte)(lower - 32) : lower;
        int i = 0;
        while (i <= last)
        {
            int hit = haystack.Slice(i, last - i + 1).IndexOfAny(lower, upper);
            if (hit < 0) return -1;
            i += hit;
            int j = 1;
            while (j < needle.Length && AsciiLower(haystack[i + j]) == AsciiLower(needle[j])) j++;
            if (j == needle.Length) return i;
            i++;
        }
        return -1;
    }

    public static string Snippet(ReadOnlySpan<byte> data, int index, int length)
    {
        int start = Math.Max(0, index - SnippetRadius);
        int end = Math.Min(data.Length, index + length + SnippetRadius);
        var text = new StringBuilder(end - start);
        for (int i = start; i < end; i++)
        {
            byte b = data[i];
            text.Append(b is >= 0x20 and < 0x7F ? (char)b : '.');
        }
        return text.ToString();
    }

    public static string Clip(string text, int max)
    {
        string flat = text.ReplaceLineEndings(" ");
        return flat.Length <= max ? flat : flat[..max] + "...";
    }

    private static byte AsciiLower(byte b) => b is >= (byte)'A' and <= (byte)'Z' ? (byte)(b + 32) : b;
}
