namespace CppSpy.Core.Assets;

public sealed record AssetQuery(string Text, string Category, string? TypeName)
{
    public IReadOnlyList<AssetRow> Apply(IReadOnlyList<AssetRow> rows)
    {
        string needle = Text.Trim();
        var shown = new List<AssetRow>();
        foreach (var row in rows)
        {
            if (!AssetCategory.Includes(Category, row.TypeName)) continue;
            if (TypeName is not null && row.TypeName != TypeName) continue;
            if (needle.Length > 0 && !Matches(row, needle)) continue;
            shown.Add(row);
        }
        return shown;
    }

    private static bool Matches(AssetRow row, string needle) =>
        row.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
        row.TypeName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
        row.ScriptName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
        row.File.Contains(needle, StringComparison.OrdinalIgnoreCase);
}
