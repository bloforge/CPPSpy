using System.Globalization;
using System.Text.Json;

namespace CppSpy.Core;

public readonly record struct TabKey(string Kind, ulong Value)
{
    private const int MaxTabs = 64;

    public static bool TryParse(string text, out TabKey key)
    {
        key = default;
        int colon = text.IndexOf(':');
        if (colon <= 0 || colon == text.Length - 1) return false;
        string kind = text[..colon];
        if (kind is not ("fn" or "type" or "script")) return false;
        var style = kind == "fn" ? NumberStyles.HexNumber : NumberStyles.None;
        if (!ulong.TryParse(text[(colon + 1)..], style, CultureInfo.InvariantCulture, out ulong value)) return false;
        key = new TabKey(kind, value);
        return true;
    }

    public override string ToString() => Kind == "fn" ? $"fn:{Value:X}" : $"{Kind}:{Value}";

    internal static string Encode(IEnumerable<TabKey> tabs) =>
        JsonSerializer.Serialize(tabs.Take(MaxTabs).Select(tab => tab.ToString()).ToList());

    internal static IReadOnlyList<TabKey> Decode(string? json)
    {
        var keys = new List<TabKey>();
        if (json is null) return keys;
        string?[]? texts;
        try { texts = JsonSerializer.Deserialize<string?[]>(json); }
        catch (JsonException) { return keys; }
        if (texts is null) return keys;
        foreach (string? text in texts.Take(MaxTabs))
            if (text is not null && TryParse(text, out var key)) keys.Add(key);
        return keys;
    }
}
