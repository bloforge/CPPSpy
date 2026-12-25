using System.Text;
using CppSpy.Core.Manifest;

namespace CppSpy.Core.Packages;

public static class PackageText
{
    public const int MaxBytes = 16 << 20;
    private const int MaxLineLength = 4000;
    private static readonly UTF8Encoding Strict = new(false, true);

    public static Result<string> Decode(byte[] data)
    {
        if (data.Length > MaxBytes) return Result<string>.Fail($"the file is too large to show ({data.Length:N0} bytes)");
        if (ManifestXml.IsBinary(data)) return ManifestXml.Format(data);
        if (data.AsSpan().Contains((byte)0)) return Result<string>.Fail("the file is not text");
        var bytes = data.AsSpan();
        if (bytes.StartsWith(Encoding.UTF8.Preamble)) bytes = bytes[Encoding.UTF8.Preamble.Length..];
        try { return Result<string>.Ok(BreakLongLines(Strict.GetString(bytes))); }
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
