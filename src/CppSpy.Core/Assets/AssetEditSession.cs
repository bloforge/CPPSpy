using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public sealed class AssetEditSession
{
    private readonly Dictionary<(string File, long PathId), (AssetRow Row, byte[] Bytes, string Kind)> _edits = new();

    public sealed record AssetChange(AssetRow Row, string Kind, long Before, long After);

    public int Count => _edits.Count;

    public bool IsChanged(AssetRow row) => _edits.ContainsKey((row.File, row.Object.PathId));

    public void Stage(AssetRow row, byte[] bytes, string kind = "edit") => _edits[(row.File, row.Object.PathId)] = (row, bytes, kind);

    public IReadOnlyList<AssetChange> Changes =>
        _edits.Values.OrderBy(edit => edit.Row.Name, StringComparer.Ordinal).Select(edit => new AssetChange(edit.Row, edit.Kind, edit.Row.Object.Size, edit.Bytes.LongLength)).ToList();

    public void UndoAll()
    {
        _edits.Clear();
        _streamAppends.Clear();
        _streamEnds.Clear();
    }

    private readonly Dictionary<string, long> _streamEnds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<(long Offset, byte[] Bytes)>> _streamAppends = new(StringComparer.OrdinalIgnoreCase);

    public Result<bool> StageSound(AssetRow row, byte[] wav, IReadOnlyDictionary<string, StreamSource> streams)
    {
        if (row.TypeName != "AudioClip") return Result<bool>.Fail("object is not an AudioClip");
        var info = AudioClipReader.Read(row.Serialized, row.Object);
        if (!info.IsOk) return Result<bool>.Fail(info.Error!);
        string stream = Path.GetFileName(info.Value!.Source);
        if (stream.Length == 0 || !streams.TryGetValue(stream, out var source)) return Result<bool>.Fail($"the sound's data is in {stream}, which is not loaded");
        var pcm = WavReader.ToPcm16(wav);
        if (!pcm.IsOk) return Result<bool>.Fail(pcm.Error!);
        var bank = SoundBankWriter.Build(pcm.Value!);
        if (!bank.IsOk) return Result<bool>.Fail(bank.Error!);
        var original = row.Serialized.ObjectBytes(row.Object);
        if (!original.IsOk) return Result<bool>.Fail(original.Error!);
        long offset = AudioClipEncoder.AlignResource(_streamEnds.TryGetValue(stream, out long end) ? end : source.Length);
        var rewritten = AudioClipEncoder.Rewrite(original.Value!, row.Serialized.BigEndian, pcm.Value!, info.Value.Source, offset, bank.Value!.Length);
        if (!rewritten.IsOk) return Result<bool>.Fail(rewritten.Error!);
        Stage(row, rewritten.Value!, "sound");
        if (!_streamAppends.TryGetValue(stream, out var appends)) _streamAppends[stream] = appends = [];
        appends.Add((offset, bank.Value!));
        _streamEnds[stream] = offset + bank.Value!.Length;
        return Result<bool>.Ok(true);
    }

    private Result<bool> WriteStreams(IReadOnlyDictionary<string, StreamSource> streams, string folder, Dictionary<string, string> replacements, ApkArchive archive)
    {
        foreach (var (stream, appends) in _streamAppends)
        {
            if (!streams.TryGetValue(stream, out var source)) return Result<bool>.Fail($"{stream} is not loaded");
            string entry = archive.FileNames().FirstOrDefault(name => string.Equals(Path.GetFileName(name), stream, StringComparison.OrdinalIgnoreCase)) ?? "";
            if (entry.Length == 0) return Result<bool>.Fail($"{stream} is not a file of the package");
            string target = Path.Combine(folder, "stream-" + Guid.NewGuid().ToString("N"));
            try
            {
                using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                long copied = 0;
                while (copied < source.Length)
                {
                    int take = (int)Math.Min(StreamCopy, source.Length - copied);
                    var read = source.ReadRange(copied, take);
                    if (!read.IsOk) return Result<bool>.Fail(read.Error!);
                    output.Write(read.Value!);
                    copied += take;
                }
                foreach (var (offset, bytes) in appends.OrderBy(append => append.Offset))
                {
                    output.Write(new byte[offset - output.Length]);
                    output.Write(bytes);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Result<bool>.Fail($"cannot write {stream}: {exception.Message}");
            }
            replacements[entry] = target;
        }
        return Result<bool>.Ok(true);
    }

    private const int StreamCopy = 16 << 20;

    public bool Undo(AssetRow row) => _edits.Remove((row.File, row.Object.PathId));

    public static Result<byte[]> EncodeText(AssetRow row, byte[] text)
    {
        if (row.TypeName != "TextAsset") return Result<byte[]>.Fail("object is not a TextAsset");
        return Result<byte[]>.Ok(TextAssetEncoder.Encode(row.Name, text, row.Serialized.BigEndian));
    }

    public Result<IReadOnlyList<string>> Save(IReadOnlyList<(string Name, UnityBundle Bundle)> bundles, string folder, IReadOnlySet<string> protectedPaths)
    {
        if (_edits.Count == 0) return Result<IReadOnlyList<string>>.Fail("no changes to save");
        if (_streamAppends.Count > 0) return Result<IReadOnlyList<string>>.Fail("replaced sounds are saved only as a new APK for now");
        var planned = Plan(bundles, folder, EditedName);
        if (!planned.IsOk) return Result<IReadOnlyList<string>>.Fail(planned.Error!);
        foreach (var output in planned.Value!)
        {
            string full = Path.GetFullPath(output.Target);
            if (protectedPaths.Contains(full)) return Result<IReadOnlyList<string>>.Fail("refusing to write over a loaded file");
            if (File.Exists(full)) return Result<IReadOnlyList<string>>.Fail($"{Path.GetFileName(full)} already exists");
        }

        var written = new List<string>();
        foreach (var output in planned.Value!)
        {
            var result = WriteOutput(bundles, output);
            if (!result.IsOk) return Result<IReadOnlyList<string>>.Fail(result.Error!);
            written.Add(output.Target);
        }
        return Result<IReadOnlyList<string>>.Ok(written);
    }

    public Result<long> SaveAsArchive(IReadOnlyList<(string Name, UnityBundle Bundle)> bundles, IReadOnlyDictionary<string, StreamSource> streams, string archivePath, string outputPath, CancellationToken token = default)
    {
        if (_edits.Count == 0) return Result<long>.Fail("no changes to save");
        string folder = Path.Combine(Path.GetTempPath(), "cppspy-apk-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            var planned = Plan(bundles, folder, Path.GetFileName);
            if (!planned.IsOk) return Result<long>.Fail(planned.Error!);
            var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var output in planned.Value!)
            {
                var result = WriteOutput(bundles, output, token);
                if (!result.IsOk) return Result<long>.Fail(result.Error!);
                replacements[output.Source] = output.Target;
            }
            var opened = ApkArchive.Open(archivePath);
            if (!opened.IsOk) return Result<long>.Fail(opened.Error!);
            using (var archive = opened.Value!)
            {
                var streamed = WriteStreams(streams, folder, replacements, archive);
                if (!streamed.IsOk) return Result<long>.Fail(streamed.Error!);
            }
            return ApkRewriter.Write(archivePath, outputPath, replacements, token);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<long>.Fail($"cannot save the package: {exception.Message}");
        }
        finally
        {
            DeleteFolderQuietly(folder);
        }
    }

    public IReadOnlyList<string> ChangedBundles(IReadOnlyList<(string Name, UnityBundle Bundle)> bundles) =>
        Plan(bundles, Path.GetTempPath(), Path.GetFileName) is { IsOk: true } planned
            ? planned.Value!.Where(output => output.Entries is not null).Select(output => output.Source).ToList()
            : [];

    public Result<long> SaveBundle(IReadOnlyList<(string Name, UnityBundle Bundle)> bundles, string bundleName, string outputPath, CancellationToken token = default, IProgress<long>? progress = null)
    {
        if (_edits.Count == 0) return Result<long>.Fail("no changes to save");
        var planned = Plan(bundles, Path.GetTempPath(), Path.GetFileName);
        if (!planned.IsOk) return Result<long>.Fail(planned.Error!);
        if (planned.Value!.FirstOrDefault(output => output.Entries is not null && output.Source == bundleName) is not { } target)
            return Result<long>.Fail($"{Path.GetFileName(bundleName)} has no edited objects");
        return BundleWriter.WriteFile(bundles[target.Bundle].Bundle, target.Entries!, outputPath, token, progress);
    }

    private Result<List<Output>> Plan(IReadOnlyList<(string Name, UnityBundle Bundle)> bundles, string folder, Func<string, string> naming)
    {
        var groups = new Dictionary<SerializedFile, (string File, Dictionary<long, byte[]> Objects)>(ReferenceEqualityComparer.Instance);
        foreach (var (row, bytes, _) in _edits.Values)
        {
            if (!groups.TryGetValue(row.Serialized, out var group)) group = (row.File, new Dictionary<long, byte[]>());
            group.Objects[row.Object.PathId] = bytes;
            groups[row.Serialized] = group;
        }

        var entryKeys = EntryKeys(bundles);
        var bundleEntries = new Dictionary<int, Dictionary<int, byte[]>>();
        var outputs = new List<Output>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (serialized, (file, objects)) in groups)
        {
            var rewritten = SerializedFileWriter.Replace(serialized.RawBytes, objects);
            if (!rewritten.IsOk) return Result<List<Output>>.Fail(rewritten.Error!);
            if (entryKeys.TryGetValue(file, out var where))
            {
                if (!bundleEntries.TryGetValue(where.Bundle, out var entries)) bundleEntries[where.Bundle] = entries = new Dictionary<int, byte[]>();
                entries[where.Entry] = rewritten.Value!;
            }
            else
            {
                outputs.Add(new Output(file, Path.Combine(folder, ModuleFileName.Pick(naming(file), names)), rewritten.Value, 0, null));
            }
        }

        foreach (var (bundleIndex, entries) in bundleEntries)
        {
            string source = bundles[bundleIndex].Name;
            outputs.Add(new Output(source, Path.Combine(folder, ModuleFileName.Pick(naming(source), names)), null, bundleIndex, entries));
        }
        return Result<List<Output>>.Ok(outputs);
    }

    private static Result<bool> WriteOutput(IReadOnlyList<(string Name, UnityBundle Bundle)> bundles, Output output, CancellationToken token = default)
    {
        if (output.Bytes is not null)
        {
            try
            {
                File.WriteAllBytes(output.Target, output.Bytes);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return Result<bool>.Fail($"cannot write {Path.GetFileName(output.Target)}: {exception.Message}");
            }
            return Result<bool>.Ok(true);
        }
        return WriteBundle(bundles[output.Bundle].Bundle, output.Entries!, output.Target, token);
    }

    private static Result<bool> WriteBundle(UnityBundle bundle, IReadOnlyDictionary<int, byte[]> entries, string path, CancellationToken token = default)
    {
        var written = BundleWriter.WriteFile(bundle, entries, path, token);
        return written.IsOk ? Result<bool>.Ok(true) : Result<bool>.Fail(written.Error!);
    }

    private static void DeleteFolderQuietly(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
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

    private sealed record Output(string Source, string Target, byte[]? Bytes, int Bundle, IReadOnlyDictionary<int, byte[]>? Entries);
}
