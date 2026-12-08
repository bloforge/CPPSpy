using System.Collections.Concurrent;
using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public sealed record AssetSearchHit(string File, long PathId, string TypeName, string ObjectName, string Script, string Field, string Kind, string Snippet);

public sealed record AssetSearchResult(IReadOnlyList<AssetSearchHit> Hits, int Scanned, bool LimitReached);

public static class AssetSearch
{
    public const int DefaultLimit = 1000;

    internal const int TextAssetClassId = 49;
    internal const int MonoBehaviourClassId = 114;
    private const int ProgressEvery = 256;
    private const int NameSnippetLength = 160;

    public static Result<AssetSearchResult> Run(IReadOnlyList<AssetRow> rows, Il2CppProgram? program, string text, bool hex, int limit, IProgress<int>? progress, CancellationToken token)
    {
        if (text.Length == 0) return Result<AssetSearchResult>.Fail("search text is empty");
        if (limit < 1) return Result<AssetSearchResult>.Fail("result limit must be at least 1");
        byte[] needle;
        if (hex)
        {
            var parsed = ByteSearch.ParseHex(text);
            if (!parsed.IsOk) return Result<AssetSearchResult>.Fail(parsed.Error!);
            needle = parsed.Value!;
        }
        else
        {
            needle = Encoding.UTF8.GetBytes(text);
        }

        var typeDefs = new ConcurrentDictionary<(string Assembly, string Namespace, string Name), int>();
        var hits = new ConcurrentBag<AssetSearchHit>();
        int found = 0;
        int scanned = 0;
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Environment.ProcessorCount };
        Parallel.For(0, rows.Count, options, (index, state) =>
        {
            if (Volatile.Read(ref found) > limit)
            {
                state.Stop();
                return;
            }
            foreach (var hit in ScannedHits(rows[index], program, text, needle, hex, typeDefs))
            {
                if (Interlocked.Increment(ref found) > limit)
                {
                    state.Stop();
                    return;
                }
                hits.Add(hit);
            }
            int done = Interlocked.Increment(ref scanned);
            if (done % ProgressEvery == 0) progress?.Report(done);
        });
        token.ThrowIfCancellationRequested();
        var ordered = hits.OrderBy(hit => hit.File, StringComparer.OrdinalIgnoreCase).ThenBy(hit => hit.PathId).Take(limit).ToList();
        return Result<AssetSearchResult>.Ok(new AssetSearchResult(ordered, scanned, found > limit));
    }

    private static List<AssetSearchHit> ScannedHits(AssetRow row, Il2CppProgram? program, string text, byte[] needle, bool hex, ConcurrentDictionary<(string Assembly, string Namespace, string Name), int> typeDefs)
    {
        try
        {
            return ScanRow(row, program, text, needle, hex, typeDefs);
        }
        catch (AssetFormatException)
        {
            return [];
        }
    }

    private static List<AssetSearchHit> ScanRow(AssetRow row, Il2CppProgram? program, string text, byte[] needle, bool hex, ConcurrentDictionary<(string Assembly, string Namespace, string Name), int> typeDefs)
    {
        var hits = new List<AssetSearchHit>();
        var file = row.Serialized;
        var obj = row.Object;
        if (!hex && row.Name.Contains(text, StringComparison.OrdinalIgnoreCase))
            hits.Add(new AssetSearchHit(row.File, obj.PathId, row.TypeName, row.Name, row.ScriptName, "", "name", ByteSearch.Clip(row.Name, NameSnippetLength)));

        if (!hex && obj.ClassId == TextAssetClassId)
        {
            if (file.TextAssetBytes(obj) is { IsOk: true } textBytes)
                AddBytesHit(hits, row, textBytes.Value!, needle, "text", ignoreCase: true);
            return hits;
        }

        if (!hex && obj.ClassId == MonoBehaviourClassId && program is not null && TypedMonoBehaviour(file, obj, program, typeDefs) is { } typed)
        {
            foreach (var child in typed.Children ?? [])
                WalkStrings(child, "", text, row, hits);
            return hits;
        }

        if (file.ObjectBytes(obj) is { IsOk: true } bytes)
            AddBytesHit(hits, row, bytes.Value!, needle, hex ? "bytes" : "raw", ignoreCase: !hex);
        return hits;
    }

    private static void AddBytesHit(List<AssetSearchHit> hits, AssetRow row, byte[] data, byte[] needle, string kind, bool ignoreCase)
    {
        int at = ByteSearch.IndexOf(data, needle, ignoreCase);
        if (at < 0) return;
        hits.Add(new AssetSearchHit(row.File, row.Object.PathId, row.TypeName, row.Name, row.ScriptName, "", kind, ByteSearch.Snippet(data, at, needle.Length)));
    }

    internal static AssetValue? TypedMonoBehaviour(SerializedFile file, SerializedObject obj, Il2CppProgram program, ConcurrentDictionary<(string Assembly, string Namespace, string Name), int> typeDefs)
    {
        if (file.MonoBehaviour(obj) is not { IsOk: true } info || info.Value!.Script is not { } script) return null;
        int typeDef = typeDefs.GetOrAdd((script.AssemblyName, script.Namespace, script.ClassName),
            key => MonoBehaviourReader.FindTypeDef(program, key.Assembly, key.Namespace, key.Name) is { IsOk: true } found ? found.Value : -1);
        if (typeDef < 0) return null;
        try
        {
            return MonoBehaviourReader.Read(program, typeDef, info.Value!.Payload, file.BigEndian) is { IsOk: true } value ? value.Value : null;
        }
        catch (AssetFormatException)
        {
            return null;
        }
    }

    private static void WalkStrings(AssetValue value, string path, string text, AssetRow row, List<AssetSearchHit> hits)
    {
        string field = path.Length == 0 ? value.Name : path + "." + value.Name;
        if (value.Kind == AssetKind.String && value.Value is string content && content.Contains(text, StringComparison.OrdinalIgnoreCase))
            hits.Add(new AssetSearchHit(row.File, row.Object.PathId, row.TypeName, row.Name, row.ScriptName, field, "field", ByteSearch.Clip(content, NameSnippetLength)));
        if (value.Children is null) return;
        foreach (var child in value.Children) WalkStrings(child, field, text, row, hits);
    }
}
