using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class AssetFiles
{
    private const long MaxMemoryBytes = 256L << 20;

    public static Result<IReadOnlyList<StreamSource>> FromArchive(string archivePath)
    {
        var opened = ApkArchive.Open(archivePath);
        if (!opened.IsOk) return Result<IReadOnlyList<StreamSource>>.Fail(opened.Error!);
        using var archive = opened.Value!;
        var stored = ZipStoredEntries.Find(archivePath);
        var sources = new List<StreamSource>();
        foreach (string name in archive.AllFileNames())
        {
            bool stream = AssetCatalog.IsStreamName(name);
            if (!stream && !AssetCatalog.IsAssetName(name)) continue;
            string shown = stream ? Path.GetFileName(name) : name;
            long length = archive.EntryLength(name) ?? 0;
            if (stored.TryGetValue(name, out var place))
            {
                sources.Add(StreamSource.FromFile(shown, archivePath, place.Offset, place.Length));
            }
            else if (stream && length > MaxMemoryBytes)
            {
                sources.Add(new StreamSource(shown, length, (offset, count) => ReadRange(archivePath, name, offset, count)));
            }
            else
            {
                var bytes = archive.Read(name);
                if (bytes.IsOk) sources.Add(StreamSource.FromBytes(shown, bytes.Value!));
            }
        }
        return Result<IReadOnlyList<StreamSource>>.Ok(sources);
    }

    public static Result<IReadOnlyList<StreamSource>> FromFile(string path)
    {
        string? stem = path.EndsWith(".split0", StringComparison.OrdinalIgnoreCase) ? path[..^".split0".Length] : null;
        var paths = new List<string> { path };
        if (stem is not null)
            for (int index = 1; File.Exists($"{stem}.split{index}"); index++) paths.Add($"{stem}.split{index}");
        string folder = Path.GetDirectoryName(path) ?? "";
        string scripts = Path.Combine(folder, "globalgamemanagers.assets");
        if (File.Exists(scripts) && !paths.Contains(scripts, StringComparer.OrdinalIgnoreCase)) paths.Add(scripts);
        try
        {
            paths.AddRange(Directory.EnumerateFiles(folder).Where(AssetCatalog.IsStreamName));
            return Result<IReadOnlyList<StreamSource>>.Ok(paths.Select(file => StreamSource.FromFile(Path.GetFileName(file), file, 0, new FileInfo(file).Length)).ToList());
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<IReadOnlyList<StreamSource>>.Fail($"cannot read {Path.GetFileName(path)}: {exception.Message}");
        }
    }

    private static Result<byte[]> ReadRange(string archivePath, string entry, long offset, int count)
    {
        var opened = ApkArchive.Open(archivePath);
        if (!opened.IsOk) return Result<byte[]>.Fail(opened.Error!);
        using var archive = opened.Value!;
        return archive.ReadRange(entry, offset, count);
    }
}
