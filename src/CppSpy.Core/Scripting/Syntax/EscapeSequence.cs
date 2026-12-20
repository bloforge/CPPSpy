using System.Globalization;
using System.Text;

namespace CppSpy.Core.Scripting.Syntax;

internal static class EscapeSequence
{
    public static string? Read(string text, ref int index, int limit)
    {
        if (index + 1 >= limit) return null;
        char code = text[index + 1];
        int consumed = 2;
        string? value = code switch
        {
            '\'' => "'",
            '"' => "\"",
            '\\' => "\\",
            '0' => "\0",
            'a' => "\a",
            'b' => "\b",
            'f' => "\f",
            'n' => "\n",
            'r' => "\r",
            't' => "\t",
            'v' => "\v",
            'u' => Hex(text, index + 2, limit, 4, ref consumed),
            'U' => Hex(text, index + 2, limit, 8, ref consumed),
            'x' => HexVariable(text, index + 2, limit, ref consumed),
            _ => null,
        };
        if (value is null) return null;
        index += consumed;
        return value;
    }

    private static string? Hex(string text, int start, int limit, int digits, ref int consumed)
    {
        if (start + digits > limit) return null;
        for (int i = start; i < start + digits; i++)
        {
            if (!Uri.IsHexDigit(text[i])) return null;
        }
        consumed = 2 + digits;
        int codePoint = int.Parse(text.AsSpan(start, digits), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        if (codePoint > 0x10FFFF || (codePoint >= 0xD800 && codePoint <= 0xDFFF && digits == 8)) return null;
        return char.ConvertFromUtf32(codePoint is >= 0xD800 and <= 0xDFFF ? 0xFFFD : codePoint);
    }

    private static string? HexVariable(string text, int start, int limit, ref int consumed)
    {
        var builder = new StringBuilder();
        int i = start;
        while (i < limit && i < start + 4 && Uri.IsHexDigit(text[i])) i++;
        if (i == start) return null;
        consumed = 2 + (i - start);
        return ((char)int.Parse(text.AsSpan(start, i - start), NumberStyles.HexNumber, CultureInfo.InvariantCulture)).ToString();
    }
}
