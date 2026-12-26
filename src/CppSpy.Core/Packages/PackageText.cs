using System.Text;
using CppSpy.Core.Manifest;

namespace CppSpy.Core.Packages;

public static class PackageText
{
    public const int MaxBytes = 16 << 20;
    private const int MaxLineLength = 4000;
    private static readonly UTF8Encoding Strict = new(false, true);
    private static readonly UnicodeEncoding StrictLittle = new(false, false, true);
    private static readonly UnicodeEncoding StrictBig = new(true, false, true);

    public static Result<string> Decode(byte[] data)
    {
        if (data.Length > MaxBytes) return Result<string>.Fail($"the file is too large to show ({data.Length:N0} bytes)");
        if (ManifestXml.IsBinary(data)) return ManifestXml.Format(data);
        if (Wide(data) is { } wide) return DecodeWith(wide, data.AsSpan(2));
        if (data.AsSpan().Contains((byte)0)) return Result<string>.Fail("the file is not text");
        var bytes = data.AsSpan();
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[Encoding.UTF8.Preamble.Length..];
        return DecodeWith(Strict, bytes);
    }

    private static UnicodeEncoding? Wide(byte[] data) => data switch
    {
        [0xFF, 0xFE, ..] when data.Length % 2 == 0 => StrictLittle,
        [0xFE, 0xFF, ..] when data.Length % 2 == 0 => StrictBig,
        _ => null,
    };

    private static Result<string> DecodeWith(Encoding encoding, ReadOnlySpan<byte> bytes)
    {
        try { return Result<string>.Ok(BreakLongLines(encoding.GetString(bytes))); }
        catch (DecoderFallbackException) { return Result<string>.Fail("the file is not text"); }
    }

    internal static string BreakLongLines(string text)
    {
        var builder = new StringBuilder(text.Length);
        int column = 0;
        foreach (char character in text)
        {
            if (column >= MaxLineLength && character is not ('\r' or '\n') && !char.IsLowSurrogate(character))
            {
                builder.Append('\n');
                column = 0;
            }
            builder.Append(character);
            column = character is '\n' ? 0 : column + 1;
        }
        return builder.ToString();
    }
}
