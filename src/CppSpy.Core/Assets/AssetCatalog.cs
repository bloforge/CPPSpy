using System.Text.RegularExpressions;

namespace CppSpy.Core.Assets;

public sealed record AssetCatalog(IReadOnlyList<AssetRow> Rows, IReadOnlyList<string> Skipped)
{
    private static readonly Regex AssetNamePattern = new(
        @"(\.assets|\.sharedassets\d*|\.unity3d|\.bundle|\.split\d+|globalgamemanagers(\.assets)?|level\d+|\.resource)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly byte[] BundleSignature = "UnityFS\0"u8.ToArray();

    public static bool IsAssetName(string name) => AssetNamePattern.IsMatch(Path.GetFileName(name));

    public static AssetCatalog Load(IEnumerable<(string Name, byte[] Bytes)> files)
    {
        var rows = new List<AssetRow>();
        var skipped = new List<string>();
        foreach (var (name, bytes) in files)
        {
            if (bytes.AsSpan().StartsWith(BundleSignature)) AddBundle(name, bytes, rows, skipped);
            else AddSerialized(name, bytes, rows, skipped, reportFailure: true);
        }
        return new AssetCatalog(rows, skipped);
    }

    public static IReadOnlyList<AssetRow> Filter(IReadOnlyList<AssetRow> rows, string text, string? typeName)
    {
        string needle = text.Trim();
        return rows.Where(row =>
            (typeName is null || row.TypeName == typeName) &&
            (needle.Length == 0 ||
             row.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
             row.TypeName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
             row.File.Contains(needle, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    private static void AddBundle(string name, byte[] bytes, List<AssetRow> rows, List<string> skipped)
    {
        var opened = UnityBundle.Open(bytes);
        if (!opened.IsOk)
        {
            skipped.Add($"{name}: {opened.Error}");
            return;
        }
        var bundle = opened.Value!;
        for (int i = 0; i < bundle.Entries.Count; i++)
        {
            var read = bundle.Read(i);
            if (!read.IsOk) continue;
            AddSerialized($"{name}/{bundle.Entries[i].Name}", read.Value!, rows, skipped, reportFailure: false);
        }
    }

    private static void AddSerialized(string name, byte[] bytes, List<AssetRow> rows, List<string> skipped, bool reportFailure)
    {
        var opened = SerializedFile.Open(bytes);
        if (!opened.IsOk)
        {
            if (reportFailure) skipped.Add($"{name}: {opened.Error}");
            return;
        }
        var file = opened.Value!;
        foreach (var obj in file.Objects)
            rows.Add(new AssetRow(name, file, obj, SerializedFile.ClassName(obj.ClassId), file.ObjectName(obj)));
    }
}
