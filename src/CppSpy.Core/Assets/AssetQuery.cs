using System.Globalization;

namespace CppSpy.Core.Assets;

public sealed record AssetQuery(string Text, string Category, string? TypeName, string? File = null, long MinBytes = 0, long MaxBytes = long.MaxValue)
{
    public IReadOnlyList<AssetRow> Apply(IReadOnlyList<AssetRow> rows)
    {
        string needle = Text.Trim();
        var shown = new List<AssetRow>();
        foreach (var row in rows)
        {
            if (!AssetCategory.Includes(Category, row.TypeName)) continue;
            if (TypeName is not null && row.TypeName != TypeName) continue;
            if (File is not null && row.File != File) continue;
            if (row.Object.Size < MinBytes || row.Object.Size > MaxBytes) continue;
            if (needle.Length > 0 && !Matches(row, needle)) continue;
            shown.Add(row);
        }
        return shown;
    }

    public static long ParseKilobytes(string text, long fallback)
    {
        if (!long.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long kilobytes)) return fallback;
        return kilobytes is < 0 or > long.MaxValue / 1024 ? fallback : kilobytes * 1024;
    }

    public static string ShortName(string text, int max)
    {
        if (max < 5 || text.Length <= max) return text;
        int content = max - 3;
        int head = content * 2 / 3;
        int tail = content - head;
        return text[..head] + "..." + text[^tail..];
    }

    private static bool Matches(AssetRow row, string needle) =>
        row.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
        row.TypeName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
        row.ScriptName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
        row.File.Contains(needle, StringComparison.OrdinalIgnoreCase);
}
