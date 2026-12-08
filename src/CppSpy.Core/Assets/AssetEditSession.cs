using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public sealed class AssetEditSession
{
    private readonly Dictionary<(string File, long PathId), (AssetRow Row, byte[] Bytes)> _edits = new();

    public int Count => _edits.Count;

    public bool IsChanged(AssetRow row) => _edits.ContainsKey((row.File, row.Object.PathId));

    public void Stage(AssetRow row, byte[] bytes) => _edits[(row.File, row.Object.PathId)] = (row, bytes);

    public bool Undo(AssetRow row) => _edits.Remove((row.File, row.Object.PathId));

    public static Result<byte[]> EncodeText(AssetRow row, byte[] text)
    {
        if (row.TypeName != "TextAsset") return Result<byte[]>.Fail("object is not a TextAsset");
        return Result<byte[]>.Ok(TextAssetEncoder.Encode(row.Name, text, row.Serialized.BigEndian));
    }

    public Result<IReadOnlyList<string>> Save(IReadOnlyList<(string Name, UnityBundle Bundle)> bundles, string folder, IReadOnlySet<string> protectedPaths)
    {
        if (_edits.Count == 0) return Result<IReadOnlyList<string>>.Fail("no changes to save");
        var groups = new Dictionary<SerializedFile, (string File, Dictionary<long, byte[]> Objects)>(ReferenceEqualityComparer.Instance);
        foreach (var (row, bytes) in _edits.Values)
        {
            if (!groups.TryGetValue(row.Serialized, out var group)) group = (row.File, new Dictionary<long, byte[]>());
            group.Objects[row.Object.PathId] = bytes;
            groups[row.Serialized] = group;
        }

        var entryKeys = EntryKeys(bundles);
        var bundleEntries = new Dictionary<int, Dictionary<int, byte[]>>();
        var planned = new List<(string Path, byte[] Bytes)>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (serialized, (file, objects)) in groups)
        {
            var rewritten = SerializedFileWriter.Replace(serialized.RawBytes, objects);
            if (!rewritten.IsOk) return Result<IReadOnlyList<string>>.Fail(rewritten.Error!);
            if (entryKeys.TryGetValue(file, out var where))
            {
                if (!bundleEntries.TryGetValue(where.Bundle, out var entries)) bundleEntries[where.Bundle] = entries = new Dictionary<int, byte[]>();
                entries[where.Entry] = rewritten.Value!;
            }
            else
            {
                planned.Add((Path.Combine(folder, ModuleFileName.Pick(EditedName(file), names)), rewritten.Value!));
            }
        }

        var bundleOutputs = new List<(string Path, int Bundle, Dictionary<int, byte[]> Entries)>();
        foreach (var (bundleIndex, entries) in bundleEntries)
            bundleOutputs.Add((Path.Combine(folder, ModuleFileName.Pick(EditedName(bundles[bundleIndex].Name), names)), bundleIndex, entries));

        foreach (var path in planned.Select(file => file.Path).Concat(bundleOutputs.Select(file => file.Path)))
        {
            string full = Path.GetFullPath(path);
            if (protectedPaths.Contains(full)) return Result<IReadOnlyList<string>>.Fail("refusing to write over a loaded file");
            if (File.Exists(full)) return Result<IReadOnlyList<string>>.Fail($"{Path.GetFileName(full)} already exists");
        }

        var written = new List<string>();
        foreach (var (path, bytes) in planned)
        {
            try
            {
                File.WriteAllBytes(path, bytes);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Result<IReadOnlyList<string>>.Fail($"cannot write {Path.GetFileName(path)}: {exception.Message}");
            }
            written.Add(path);
        }
        foreach (var (path, bundle, entries) in bundleOutputs)
        {
            var result = WriteBundle(bundles[bundle].Bundle, entries, path);
            if (!result.IsOk) return Result<IReadOnlyList<string>>.Fail(result.Error!);
            written.Add(path);
        }
        return Result<IReadOnlyList<string>>.Ok(written);
    }

    private static Result<bool> WriteBundle(UnityBundle bundle, IReadOnlyDictionary<int, byte[]> entries, string path)
    {
        Result<long> written;
        try
        {
            using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            written = BundleWriter.WriteTo(bundle, entries, file);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Fail($"cannot write {Path.GetFileName(path)}: {exception.Message}");
        }
        if (written.IsOk) return Result<bool>.Ok(true);
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
        return Result<bool>.Fail(written.Error!);
    }

    private static Dictionary<string, (int Bundle, int Entry)> EntryKeys(IReadOnlyList<(string Name, UnityBundle Bundle)> bundles)
    {
        var keys = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
        for (int bundle = 0; bundle < bundles.Count; bundle++)
            for (int entry = 0; entry < bundles[bundle].Bundle.Entries.Count; entry++)
                keys.TryAdd($"{bundles[bundle].Name}/{bundles[bundle].Bundle.Entries[entry].Name}", (bundle, entry));
        return keys;
    }

    private static string EditedName(string name)
    {
        string file = Path.GetFileName(name);
        return $"{Path.GetFileNameWithoutExtension(file)}.edited{Path.GetExtension(file)}";
    }
}
