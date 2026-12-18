using System.Globalization;
using System.Text.RegularExpressions;

namespace CppSpy.Core.Analysis;

public enum ConstantKind { Integer, Single }

public sealed record ConstantQuery(ConstantKind Kind, ulong Bits, bool Narrow, string Text)
{
    private static readonly Regex Decimal = new(@"^-?(\d+\.?\d*|\.\d+)$", RegexOptions.CultureInvariant);

    public static ConstantQuery? Parse(string text)
    {
        string s = text.Trim();
        if (s.Length == 0) return null;
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!ulong.TryParse(s[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out ulong hex)) return null;
            return new ConstantQuery(ConstantKind.Integer, hex, hex <= uint.MaxValue, s);
        }
        if (long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number))
            return new ConstantQuery(ConstantKind.Integer, (ulong)number, number >= int.MinValue && number <= uint.MaxValue, s);
        string body = s.EndsWith('f') || s.EndsWith('F') ? s[..^1] : s;
        if (body.Length == 0 || !Decimal.IsMatch(body)) return null;
        if (!float.TryParse(body, NumberStyles.Float, CultureInfo.InvariantCulture, out float single)) return null;
        return new ConstantQuery(ConstantKind.Single, BitConverter.SingleToUInt32Bits(single), true, s);
    }
}
