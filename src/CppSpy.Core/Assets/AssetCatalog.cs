using System.Text.RegularExpressions;

namespace CppSpy.Core.Assets;

public sealed record AssetCatalog(IReadOnlyList<AssetRow> Rows, IReadOnlyList<string> Skipped, IReadOnlyDictionary<string, StreamSource> Streams, IReadOnlyList<(string Name, UnityBundle Bundle)> Bundles)
{
    private static readonly Regex AssetNamePattern = new(
        @"(\.assets|\.sharedassets\d*|\.unity3d|\.bundle|\.split\d+|globalgamemanagers(\.assets)?|level\d+)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex SplitPattern = new(@"\.split(\d{1,6})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly byte[] BundleSignature = "UnityFS\0"u8.ToArray();

    public static bool IsAssetName(string name) => AssetNamePattern.IsMatch(Path.GetFileName(name));

    public static bool IsStreamName(string name) => Path.GetExtension(name).ToLowerInvariant() is ".ress" or ".resource";

    public static AssetCatalog Load(IEnumerable<(string Name, byte[] Bytes)> files, IEnumerable<StreamSource>? streamSources = null)
    {
        var rows = new List<AssetRow>();
        var skipped = new List<string>();
        var bundles = new List<(string Name, UnityBundle Bundle)>();
        var streams = new Dictionary<string, StreamSource>(StringComparer.OrdinalIgnoreCase);
        var assets = new List<(string Name, byte[] Bytes)>();
        var parts = new List<(string Name, byte[] Bytes)>();
        var large = new List<StreamSource>();
        foreach (var file in files)
        {
            if (IsStreamName(file.Name)) streams.TryAdd(Path.GetFileName(file.Name), StreamSource.FromBytes(Path.GetFileName(file.Name), file.Bytes));
            else assets.Add(file);
        }
        foreach (var source in streamSources ?? [])
        {
            if (IsStreamName(source.Name)) streams.TryAdd(Path.GetFileName(source.Name), source);
            else if (SplitPattern.IsMatch(source.Name) && source.Length <= Array.MaxLength && source.ReadRange(0, (int)source.Length) is { IsOk: true } part) parts.Add((source.Name, part.Value!));
            else large.Add(source);
        }
        var joined = JoinSplits(assets.Concat(parts)).Select(file => StreamSource.FromBytes(file.Name, file.Bytes)).Concat(large).ToList();
        OrderedParallel.Run(joined.Count, () => 0, (_, i) => LoadOne(joined[i]), (_, one) =>
        {
            rows.AddRange(one.Rows);
            skipped.AddRange(one.Skipped);
            bundles.AddRange(one.Bundles);
            foreach (var (name, source) in one.Streams) streams.TryAdd(name, source);
        });
        return new AssetCatalog(ResolveScripts(rows), skipped, streams, bundles);
    }

    private static AssetCatalog LoadOne(StreamSource source)
    {
        string name = source.Name;
        var rows = new List<AssetRow>();
        var skipped = new List<string>();
        var bundles = new List<(string Name, UnityBundle Bundle)>();
        var streams = new Dictionary<string, StreamSource>(StringComparer.OrdinalIgnoreCase);
        var start = source.ReadRange(0, (int)Math.Min(BundleSignature.Length, source.Length));
        if (start.IsOk && start.Value.AsSpan().SequenceEqual(BundleSignature))
        {
            AddBundle(source, rows, skipped, bundles, streams);
        }
        else if (IsStreamName(name))
        {
            streams.TryAdd(Path.GetFileName(name), source);
        }
        else
        {
            var all = source.Length > Array.MaxLength ? Result<byte[]>.Fail("file is too large to load") : source.ReadRange(0, (int)source.Length);
            if (all.IsOk) AddSerialized(name, all.Value!, rows, skipped, reportFailure: true);
            else skipped.Add($"{name}: {all.Error}");
        }
        return new AssetCatalog(rows, skipped, streams, bundles);
    }

    internal static IEnumerable<(string Name, byte[] Bytes)> JoinSplits(IEnumerable<(string Name, byte[] Bytes)> files)
    {
        foreach (var group in files.GroupBy(file => SplitPattern.Replace(file.Name, "")))
        {
            var parts = group.OrderBy(file => SplitPattern.Match(file.Name) is { Success: true } split ? int.Parse(split.Groups[1].ValueSpan) : -1).ToList();
            if (parts.Count == 1 || !SplitPattern.IsMatch(parts[0].Name))
                foreach (var part in parts) yield return part;
            else if (parts.Sum(part => (long)part.Bytes.Length) <= Array.MaxLength)
                yield return (group.Key, SerializedFile.JoinSplitParts(parts.Select(part => part.Bytes).ToList()));
        }
    }

    private static List<AssetRow> ResolveScripts(List<AssetRow> rows)
    {
        var files = new Dictionary<string, SerializedFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows) files.TryAdd(Path.GetFileName(row.File), row.Serialized);
        var scripts = new Dictionary<(SerializedFile, ScriptReference), MonoScriptInfo?>();
        return rows.Select(row =>
        {
            if (row.Serialized.ScriptOf(row.Object) is not { } reference) return row;
            if (!scripts.TryGetValue((row.Serialized, reference), out var script)) scripts[(row.Serialized, reference)] = script = Resolve(files, row.Serialized, reference);
            return row with { Script = script };
        }).ToList();
    }

    private static MonoScriptInfo? Resolve(Dictionary<string, SerializedFile> files, SerializedFile file, ScriptReference reference)
    {
        if (reference.FileId == 0) return file.MonoScriptAt(reference.PathId);
        if (reference.FileId < 0 || reference.FileId > file.Externals.Count) return null;
        return files.GetValueOrDefault(Path.GetFileName(file.Externals[reference.FileId - 1]))?.MonoScriptAt(reference.PathId);
    }

    public static IReadOnlyList<AssetRow> Filter(IReadOnlyList<AssetRow> rows, string text, string? typeName)
    {
        string needle = text.Trim();
        return rows.Where(row =>
            (typeName is null || row.TypeName == typeName) &&
            (needle.Length == 0 ||
             row.Name.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
             row.TypeName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
             row.ScriptName.Contains(needle, StringComparison.OrdinalIgnoreCase) ||
             row.File.Contains(needle, StringComparison.OrdinalIgnoreCase)))
            .ToList();
    }

    private static void AddBundle(StreamSource file, List<AssetRow> rows, List<string> skipped, List<(string Name, UnityBundle Bundle)> bundles, Dictionary<string, StreamSource> streams)
    {
        string name = file.Name;
        var opened = UnityBundle.Open(file);
        if (!opened.IsOk)
        {
            skipped.Add($"{name}: {opened.Error}");
            return;
        }
        var bundle = opened.Value!;
        bundles.Add((name, bundle));
        for (int i = 0; i < bundle.Entries.Count; i++)
        {
            if (IsStreamName(bundle.Entries[i].Name))
            {
                int index = i;
                string entry = Path.GetFileName(bundle.Entries[i].Name);
                streams.TryAdd(entry, new StreamSource(entry, bundle.Entries[i].Size, (offset, count) => bundle.ReadRange(index, offset, count)));
                continue;
            }
            var read = bundle.Read(i);
            if (!read.IsOk)
            {
                skipped.Add($"{name}/{bundle.Entries[i].Name}: {read.Error}");
                continue;
            }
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
