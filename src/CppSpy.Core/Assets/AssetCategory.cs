namespace CppSpy.Core.Assets;

public static class AssetCategory
{
    public const string All = "all";

    public const string Pictures = "pictures";

    public static readonly IReadOnlyList<string> Order = [Pictures, "sounds", "models", "text", "scripts", "scenes", "other"];

    public static string Of(string typeName) => typeName switch
    {
        "Texture2D" or "Texture2DArray" or "Texture3D" or "Cubemap" or "Sprite" or "RenderTexture" => Pictures,
        "AudioClip" => "sounds",
        "Mesh" => "models",
        "TextAsset" => "text",
        "MonoScript" or "MonoBehaviour" => "scripts",
        "GameObject" or "Transform" or "RectTransform" => "scenes",
        _ => "other",
    };

    public static bool Includes(string category, string typeName) => category == All || Of(typeName) == category;

    public static IReadOnlyDictionary<string, int> Counts(IEnumerable<AssetRow> rows)
    {
        var counts = Order.Append(All).ToDictionary(name => name, _ => 0, StringComparer.Ordinal);
        foreach (var row in rows)
        {
            counts[Of(row.TypeName)]++;
            counts[All]++;
        }
        return counts;
    }

    public static string Initial(IReadOnlyDictionary<string, int> counts) =>
        Order.FirstOrDefault(name => counts.GetValueOrDefault(name) > 0) ?? All;
}
