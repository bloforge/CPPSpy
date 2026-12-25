using System.Text;
using System.Text.Json;

namespace CppSpy.Core.Assets;

public static class TextAssetContent
{
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public static bool IsText(ReadOnlySpan<byte> bytes)
    {
        var body = WithoutBom(bytes);
        foreach (byte value in body)
        {
            if (value < 0x20 && value is not (byte)'\t' and not (byte)'\n' and not (byte)'\r' and not 0x0C) return false;
        }
        try
        {
            StrictUtf8.GetCharCount(body);
            return true;
        }
        catch (DecoderFallbackException)
        {
            return false;
        }
    }

    public static string Extension(ReadOnlySpan<byte> bytes)
    {
        if (!IsText(bytes)) return ".bytes";
        var body = WithoutBom(bytes).TrimStart(" \t\r\n"u8);
        if (body.IsEmpty) return ".txt";
        if (body[0] == (byte)'<') return ".xml";
        if (body[0] is (byte)'{' or (byte)'[' && IsJson(body)) return ".json";
        return ".txt";
    }

    private static bool IsJson(ReadOnlySpan<byte> body)
    {
        try
        {
            var reader = new Utf8JsonReader(body, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            while (reader.Read())
            {
            }
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static ReadOnlySpan<byte> WithoutBom(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith("\uFEFF"u8) ? bytes[3..] : bytes;
}
