using System.IO.Compression;

namespace CppSpy.Core.Il2Cpp;

public static class Il2CppLocator
{
    public const string ApkMetadataEntry = "assets/bin/Data/Managed/Metadata/global-metadata.dat";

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
            yield return Path.Combine(current, "global-metadata.dat");
        }
    }

    public static string? FindMetadata(string binaryPath) =>
        CandidatePaths(binaryPath).FirstOrDefault(File.Exists);
}

public sealed class ApkArchive : IDisposable
{
    private readonly ZipArchive _zip;

    private ApkArchive(ZipArchive zip, string path)
    {
        _zip = zip;
        Path = path;
    }

    public string Path { get; }

    public static bool IsArchivePath(string path) =>
        path.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".aab", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    public static Result<ApkArchive> Open(string path)
    {
        try { return Result<ApkArchive>.Ok(new ApkArchive(ZipFile.OpenRead(path), path)); }
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return Result<ApkArchive>.Fail($"failed to open '{path}' as an archive: {exception.Message}");
        }
    }

    public IReadOnlyList<string> NativeLibraries() =>
        _zip.Entries.Select(e => e.FullName)
            .Where(n => n.EndsWith(".so", StringComparison.OrdinalIgnoreCase) && n.Contains("arm64-v8a", StringComparison.OrdinalIgnoreCase))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    public string? DefaultLibrary()
    {
        var libs = NativeLibraries();
        return libs.FirstOrDefault(l => l.EndsWith("libil2cpp.so", StringComparison.OrdinalIgnoreCase)) ?? (libs.Count == 1 ? libs[0] : null);
    }

    public string? MetadataEntry() =>
        _zip.Entries.Select(e => e.FullName).FirstOrDefault(n => n.EndsWith("Metadata/global-metadata.dat", StringComparison.OrdinalIgnoreCase));

    public Result<byte[]> Read(string entryName)
    {
        var entry = _zip.GetEntry(entryName);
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

    public void Dispose() => _zip.Dispose();
}
