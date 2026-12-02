using System.Globalization;

namespace CppSpy.Core.Analysis;

public static class AddressResolver
{
    public static Result<ulong> Resolve(BinaryImage image, string text)
    {
        text = text.Trim();
        if (text.Length == 0) return Result<ulong>.Fail("enter an address or a name");

        if (ByName(image, text) is { } named) return Result<ulong>.Ok(named);

        int plusIndex = text.LastIndexOf('+');
        if (plusIndex > 0 && ByName(image, text[..plusIndex].Trim()) is { } baseAddr && ParseNumber(text[(plusIndex + 1)..], out var offset))
            return Result<ulong>.Ok(baseAddr + offset);

        if (ParseHex(text, out var address)) return Result<ulong>.Ok(address);
        return Result<ulong>.Fail($"'{text}' is not an address or a known name");
    }

    private static ulong? ByName(BinaryImage image, string name)
    {
        var function = image.Functions.FirstOrDefault(f =>
            SameName(f.Name, name)
            || SameName(f.DisplayName, name)
            || SameName(f.UserName, name)
            || f.Aliases.Any(alias => SameName(alias, name)));
        if (function is not null) return function.Addr;
        var symbol = image.DefinedSymbols.Concat(image.Exports).FirstOrDefault(s => s.Addr != 0 && (SameName(s.Name, name) || SameName(s.DisplayName, name)));
        if (symbol is not null) return symbol.Addr;
        var import = image.Imports.FirstOrDefault(s => s.PltAddr != 0 && (SameName(s.Name, name) || SameName(s.DisplayName, name)));
        return import?.PltAddr;
    }

    private static bool SameName(string? candidate, string name) =>
        candidate is not null && string.Equals(candidate, name, StringComparison.OrdinalIgnoreCase);

    private static bool ParseHex(string text, out ulong value)
    {
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) text = text[2..];
        return ulong.TryParse(text.Replace("_", ""), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out value);
    }

    private static bool ParseNumber(string text, out ulong value)
    {
        text = text.Trim();
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return ParseHex(text, out value);
        return ulong.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    public static Result<byte[]> ParseHexBytes(string text)
    {
        var cleaned = new List<char>();
        foreach (var token in text.Split(new[] { ' ', ',', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string hex = token.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? token[2..] : token;
            if (hex.Length % 2 != 0) hex = "0" + hex;
            cleaned.AddRange(hex);
        }
        if (cleaned.Count == 0) return Result<byte[]>.Fail("enter some hex bytes");
        foreach (char character in cleaned)
            if (!Uri.IsHexDigit(character)) return Result<byte[]>.Fail($"'{character}' is not a hex digit");
        return Result<byte[]>.Ok(Convert.FromHexString(new string(cleaned.ToArray())));
    }
}
