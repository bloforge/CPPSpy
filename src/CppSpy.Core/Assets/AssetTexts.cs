using System.Collections.Concurrent;
using System.Text;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public sealed record AssetText(string File, long PathId, string TypeName, string ObjectName, string Script, string Field, string Text, string? SecretCategory);

public sealed record AssetTextResult(IReadOnlyList<AssetText> Texts, int Scanned, bool LimitReached);

public static class AssetTexts
{
    public const int DefaultLimit = 100000;

    private const int ProgressEvery = 256;

    public static AssetTextResult Collect(IReadOnlyList<AssetRow> rows, Il2CppProgram? program, int limit, IProgress<int>? progress, CancellationToken token)
    {
        var typeDefs = new ConcurrentDictionary<(string Assembly, string Namespace, string Name), int>();
        var texts = new ConcurrentBag<AssetText>();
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
            foreach (var text in RowTexts(rows[index], program, typeDefs))
            {
                if (Interlocked.Increment(ref found) > limit)
                {
                    state.Stop();
                    return;
                }
                texts.Add(text);
            }
            int done = Interlocked.Increment(ref scanned);
            if (done % ProgressEvery == 0) progress?.Report(done);
        });
        token.ThrowIfCancellationRequested();
        var ordered = texts.OrderBy(text => text.File, StringComparer.OrdinalIgnoreCase).ThenBy(text => text.PathId).ThenBy(text => text.Field, StringComparer.Ordinal).Take(limit).ToList();
        return new AssetTextResult(ordered, scanned, found > limit);
    }

    private static List<AssetText> RowTexts(AssetRow row, Il2CppProgram? program, ConcurrentDictionary<(string Assembly, string Namespace, string Name), int> typeDefs)
    {
        try
        {
            return ScanRow(row, program, typeDefs);
        }
        catch (AssetFormatException)
        {
            return [];
        }
    }

    private static List<AssetText> ScanRow(AssetRow row, Il2CppProgram? program, ConcurrentDictionary<(string Assembly, string Namespace, string Name), int> typeDefs)
    {
        var texts = new List<AssetText>();
        var file = row.Serialized;
        var obj = row.Object;
        if (obj.ClassId == AssetSearch.TextAssetClassId)
        {
            if (file.TextAssetBytes(obj) is not { IsOk: true } bytes) return texts;
            if (TextAssetContent.IsText(bytes.Value!)) Add(texts, row, "", Encoding.UTF8.GetString(bytes.Value!));
            else foreach (var text in RawStrings.Find(bytes.Value!, file.BigEndian)) Add(texts, row, "", text);
            return texts;
        }
        if (obj.ClassId == AssetSearch.MonoBehaviourClassId && program is not null
            && AssetSearch.TypedMonoBehaviour(file, obj, program, typeDefs) is { } typed)
        {
            foreach (var child in typed.Children ?? []) WalkValues(child, "", row, texts);
            return texts;
        }
        if (file.ObjectBytes(obj) is not { IsOk: true } raw) return texts;
        foreach (var text in RawStrings.Find(raw.Value!, file.BigEndian))
            if (text != row.Name) Add(texts, row, "", text);
        return texts;
    }

    private static void WalkValues(AssetValue value, string path, AssetRow row, List<AssetText> texts)
    {
        string field = path.Length == 0 ? value.Name : path + "." + value.Name;
        if (value.Kind == AssetKind.String && value.Value is string content && content.Length > 0)
            Add(texts, row, field, content);
        if (value.Children is null) return;
        foreach (var child in value.Children) WalkValues(child, field, row, texts);
    }

    private static void Add(List<AssetText> texts, AssetRow row, string field, string text)
    {
        string? category = SecretScanner.CategoryOf(text);
        texts.Add(new AssetText(row.File, row.Object.PathId, row.TypeName, row.Name, row.ScriptName, field, text, category));
    }
}
