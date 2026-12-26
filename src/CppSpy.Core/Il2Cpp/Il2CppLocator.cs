using System.Buffers.Binary;
using System.IO.Compression;
using CppSpy.Core.Packages;

namespace CppSpy.Core.Il2Cpp;

public static class Il2CppLocator
{
    public static bool LooksLikeIl2Cpp(BinaryImage image) =>
        image.Exports.Any(e => e.Name is "il2cpp_init" or "il2cpp_domain_get" or "il2cpp_runtime_invoke") ||
        Path.GetFileName(image.Path).StartsWith("libil2cpp", StringComparison.OrdinalIgnoreCase);

    public static bool LooksLikeIl2CppName(string path) =>
        Path.GetFileName(path).StartsWith("libil2cpp", StringComparison.OrdinalIgnoreCase);

    public static IEnumerable<string> CandidatePaths(string binaryPath)
    {
        string? dir = Path.GetDirectoryName(binaryPath);
        if (dir is null) yield break;
        yield return Path.Combine(dir, "global-metadata.dat");

        string? current = dir;
        for (int up = 0; up < 4 && current is not null; up++, current = Path.GetDirectoryName(current))
        {
            yield return Path.Combine(current, "assets", "bin", "Data", "Managed", "Metadata", "global-metadata.dat");
            if (up > 0) yield return Path.Combine(current, "global-metadata.dat");
        }
        foreach (var sibling in SplitSiblings(dir)) yield return Path.Combine(sibling, "assets", "bin", "Data", "Managed", "Metadata", "global-metadata.dat");
    }

    private static List<string> SplitSiblings(string dir)
    {
        string? current = dir;
        for (int up = 0; up < 4 && current is not null; up++, current = Path.GetDirectoryName(current))
        {
            string name = Path.GetFileName(current);
            if (!name.StartsWith("config.", StringComparison.OrdinalIgnoreCase) && !name.StartsWith("split_config.", StringComparison.OrdinalIgnoreCase)) continue;
            if (Path.GetDirectoryName(current) is not { } parent) return [];
            try
            {
                return Directory.EnumerateDirectories(parent)
                    .Where(sibling => !string.Equals(sibling, current, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(sibling => Path.GetFileName(sibling).Equals("base", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
                    .ThenBy(sibling => sibling, StringComparer.Ordinal)
                    .Take(64)
                    .ToList();
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
        return [];
    }

    public static string? FindMetadata(string binaryPath) =>
        CandidatePaths(binaryPath).FirstOrDefault(File.Exists);
}

public sealed class ApkArchive : IDisposable
{
    private const long MaxContainerBytes = 1L << 30;
    private const long MaxListedContainerBytes = 256L << 20;
    private const int ElfHeaderBytes = 20;
    private readonly ZipArchive _zip;
    private readonly Dictionary<string, ZipArchive?> _containers = new(StringComparer.Ordinal);

    private ApkArchive(ZipArchive zip, string path)
    {
        _zip = zip;
        Path = path;
    }

    public string Path { get; }

    public static bool IsArchivePath(string path) => HasSuffix(path, ".apk", ".aab", ".zip", ".xapk", ".apks", ".apkm");

    private static bool IsContainerName(string name) => HasSuffix(name, ".apk", ".aab", ".zip", ".obb");

    private static bool IsNativeLibrary(string name) =>
        name.EndsWith(".so", StringComparison.OrdinalIgnoreCase) &&
        (name.Contains("arm64-v8a", StringComparison.OrdinalIgnoreCase) || name.Contains("x86_64", StringComparison.OrdinalIgnoreCase));

    private static bool HasSuffix(string name, params string[] suffixes) =>
        suffixes.Any(suffix => name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));

    public static Result<ApkArchive> Open(string path)
    {
        try { return Result<ApkArchive>.Ok(new ApkArchive(ZipFile.OpenRead(path), path)); }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return Result<ApkArchive>.Fail($"failed to open {PathDisplay.Mask(path)} as an archive: {exception.Message}");
        }
    }

    public IReadOnlyList<string> NativeLibraries()
    {
        var entries = AllEntries(MaxContainerBytes, withObb: false).ToList();
        var libraries = entries.Where(e => IsNativeLibrary(e.Entry.FullName) || HasSuffix(e.Name, ".so") && Is64BitElf(e.Entry)).ToList();
        if (libraries.Count == 0) libraries = entries.Where(e => Is64BitElf(e.Entry)).ToList();
        return libraries.Select(e => e.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public string? DefaultLibrary()
    {
        var libraries = NativeLibraries();
        var il2cpp = libraries.Where(l => l.EndsWith("libil2cpp.so", StringComparison.OrdinalIgnoreCase)).ToList();
        if (il2cpp.Count == 1) return il2cpp[0];
        var arm64 = il2cpp.Where(l => l.Contains("arm64-v8a/", StringComparison.OrdinalIgnoreCase)).ToList();
        if (arm64.Count == 1) return arm64[0];
        return il2cpp.Count == 0 && libraries.Count == 1 ? libraries[0] : null;
    }

    public IReadOnlyList<string> FileNames() => _zip.Entries.Select(e => e.FullName).ToList();

    public IReadOnlyList<string> AllFileNames() => AllEntries(MaxContainerBytes).Select(e => e.Name).ToList();

    public IReadOnlyList<PackageFile> Files() =>
        AllEntries(MaxListedContainerBytes).Where(e => !e.Name.EndsWith('/')).Select(e => new PackageFile(e.Name, e.Entry.Length)).ToList();

    private IEnumerable<(string Name, ZipArchiveEntry Entry)> AllEntries(long maxContainerBytes, bool withObb = true)
    {
        foreach (var entry in _zip.Entries) yield return (entry.FullName, entry);
        foreach (var container in _zip.Entries.Where(e => IsContainerName(e.FullName) && e.Length <= maxContainerBytes && (withObb || !HasSuffix(e.FullName, ".obb"))).ToList())
            if (OpenContainer(container.FullName) is { } nested)
                foreach (var entry in nested.Entries) yield return (container.FullName + "/" + entry.FullName, entry);
    }

    private static bool Is64BitElf(ZipArchiveEntry entry)
    {
        if (entry.Length < ElfHeaderBytes) return false;
        try
        {
            using var stream = entry.Open();
            var header = new byte[ElfHeaderBytes];
            stream.ReadExactly(header);
            return header.AsSpan().StartsWith("\u007fELF"u8) && header[4] == 2 && header[5] == 1 &&
                   BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(16)) is 2 or 3 &&
                   BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(18)) is 183 or 62;
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return false;
        }
    }

    public string? MetadataEntry()
    {
        const string suffix = "Metadata/global-metadata.dat";
        var direct = _zip.Entries.Select(e => e.FullName).FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
        if (direct is not null) return direct;
        foreach (var container in ContainerNames())
        {
            var nested = OpenContainer(container);
            var found = nested?.Entries.Select(e => e.FullName).FirstOrDefault(n => n.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
            if (found is not null) return container + "/" + found;
        }
        return null;
    }

    private IEnumerable<string> ContainerNames() =>
        _zip.Entries.Select(e => e.FullName).Where(IsContainerName).OrderBy(name => HasSuffix(name, ".obb")).ToList();

    private ZipArchiveEntry? Find(string entryName) =>
        _zip.GetEntry(entryName) ?? (ContainerOf(entryName) is var (container, inner) ? OpenContainer(container)?.GetEntry(inner) : null);

    public (string Container, string Inner)? ContainerOf(string entryName)
    {
        if (_zip.GetEntry(entryName) is not null) return null;
        for (int slash = entryName.IndexOf('/'); slash > 0; slash = entryName.IndexOf('/', slash + 1))
        {
            string container = entryName[..slash], inner = entryName[(slash + 1)..];
            if (IsContainerName(container) && OpenContainer(container)?.GetEntry(inner) is not null) return (container, inner);
        }
        return null;
    }

    private ZipArchive? OpenContainer(string container)
    {
        if (_containers.TryGetValue(container, out var cached)) return cached;
        ZipArchive? opened = null;
        var entry = _zip.GetEntry(container);
        if (entry is not null && entry.Length <= MaxContainerBytes) opened = OpenNested(entry);
        _containers[container] = opened;
        return opened;
    }

    private static ZipArchive? OpenNested(ZipArchiveEntry entry)
    {
        var buffer = new MemoryStream((int)entry.Length);
        try
        {
            using (var stream = entry.Open()) stream.CopyTo(buffer);
            buffer.Position = 0;
            return new ZipArchive(buffer, ZipArchiveMode.Read);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            buffer.Dispose();
            return null;
        }
    }

    public Result<byte[]> Read(string entryName)
    {
        var entry = Find(entryName);
        if (entry is null) return Result<byte[]>.Fail($"'{entryName}' not found in {PathDisplay.Mask(Path)}");
        if (entry.Length > Array.MaxLength) return Result<byte[]>.Fail($"'{entryName}' is too large to load ({entry.Length:N0} bytes)");
        try
        {
            using var stream = entry.Open();
            var buffer = new byte[entry.Length];
            int bytesRead = 0;
            while (bytesRead < buffer.Length)
            {
                int count = stream.Read(buffer, bytesRead, buffer.Length - bytesRead);
                if (count <= 0) break;
                bytesRead += count;
            }
            return Result<byte[]>.Ok(bytesRead == buffer.Length ? buffer : buffer[..bytesRead]);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return Result<byte[]>.Fail($"failed to read '{entryName}' from {PathDisplay.Mask(Path)}: {exception.Message}");
        }
    }

    public long? EntryLength(string entryName) => Find(entryName)?.Length;

    public Result<bool> CopyTo(string entryName, Stream target)
    {
        var entry = Find(entryName);
        if (entry is null) return Result<bool>.Fail($"'{entryName}' not found in {PathDisplay.Mask(Path)}");
        try
        {
            long start = target.Position;
            using (var stream = entry.Open()) stream.CopyTo(target);
            return target.Position - start == entry.Length ? Result<bool>.Ok(true) : Result<bool>.Fail($"'{entryName}' ended early in {PathDisplay.Mask(Path)}");
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return Result<bool>.Fail($"failed to read '{entryName}' from {PathDisplay.Mask(Path)}: {exception.Message}");
        }
    }

    public Result<byte[]> ReadRange(string entryName, long offset, int count)
    {
        var entry = Find(entryName);
        if (entry is null) return Result<byte[]>.Fail($"'{entryName}' not found in {PathDisplay.Mask(Path)}");
        if (offset < 0 || count < 0 || offset > entry.Length || count > entry.Length - offset)
            return Result<byte[]>.Fail($"the range asked for is outside '{entryName}'");
        try
        {
            using var stream = entry.Open();
            var scratch = new byte[81920];
            for (long skipped = 0; skipped < offset;)
            {
                int chunk = stream.Read(scratch, 0, (int)Math.Min(scratch.Length, offset - skipped));
                if (chunk <= 0) return Result<byte[]>.Fail($"'{entryName}' ended early in {PathDisplay.Mask(Path)}");
                skipped += chunk;
            }
            var buffer = new byte[count];
            int bytesRead = 0;
            while (bytesRead < count)
            {
                int read = stream.Read(buffer, bytesRead, count - bytesRead);
                if (read <= 0) return Result<byte[]>.Fail($"'{entryName}' ended early in {PathDisplay.Mask(Path)}");
                bytesRead += read;
            }
            return Result<byte[]>.Ok(buffer);
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return Result<byte[]>.Fail($"failed to read '{entryName}' from {PathDisplay.Mask(Path)}: {exception.Message}");
        }
    }

    public void Dispose()
    {
        _zip.Dispose();
        foreach (var nested in _containers.Values) nested?.Dispose();
    }
}
