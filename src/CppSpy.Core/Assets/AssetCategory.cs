namespace CppSpy.Core.Assets;

public static class AssetCategory
{
    public const string All = "all";

    public const string Pictures = "pictures";

    public const string Sounds = "sounds";

    public const string Models = "models";

    public static readonly IReadOnlyList<string> Order = [Pictures, Sounds, Models, "text", "scripts", "scenes", "other"];

    public static string Of(string typeName) => typeName switch
    {
        "Texture2D" or "Texture2DArray" or "Texture3D" or "Cubemap" or "CubemapArray" or "Sprite" or "RenderTexture" => Pictures,
        "AudioClip" => Sounds,
        "Mesh" => Models,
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
