using System.IO.Compression;
using System.Security.Cryptography;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Packages;

namespace CppSpy.Core.Scripting.Apk;

public static class ApkSaver
{
    public static Result<long> Save(string sourceApk, string outputApk, ApkChanges changes, CancellationToken token = default)
    {
        var key = ApkSigningKey.LoadOrCreate(ApkSigningKey.DefaultFolder);
        if (!key.IsOk) return Result<long>.Fail(key.Error!);
        using var signing = key.Value!;
        return Save(sourceApk, outputApk, changes, signing, token);
    }

    public static Result<long> Save(string sourceApk, string outputApk, ApkChanges changes, ApkSigningKey key, CancellationToken token = default)
    {
        if (Path.GetFullPath(sourceApk) == Path.GetFullPath(outputApk)) return Result<long>.Fail("the new package must be a different file");
        string folder = Path.Combine(Path.GetTempPath(), "cppspy-apk-save-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            var files = Files(sourceApk, changes);
            if (files.IsOk) files = IntoContainers(sourceApk, files.Value!);
            if (!files.IsOk) return Result<long>.Fail(files.Error!);
            var planned = Plan(sourceApk, files.Value!, folder);
            if (!planned.IsOk) return Result<long>.Fail(planned.Error!);
            var digests = ContentDigests(sourceApk, planned.Value!.Replacements, planned.Value.Extras);
            if (!digests.IsOk) return Result<long>.Fail(digests.Error!);
            var now = DateTime.Now;
            var manifest = ApkSigner.ManifestFiles(digests.Value!, key, now);
            if (!manifest.IsOk) return Result<long>.Fail(manifest.Error!);
            var (time, date) = ApkSigner.DosStamp(now);
            var leading = manifest.Value!.Concat(planned.Value.Extras.Select(extra => (extra.Name, extra.Data, time, date))).ToList();
            string signable = Path.Combine(folder, "signable.apk");
            var rewritten = ApkRewriter.Write(sourceApk, signable, planned.Value.Replacements, token, keepCompression: true, leading);
            if (!rewritten.IsOk) return Result<long>.Fail(rewritten.Error!);
            var plan = ApkSigner.Plan(signable, key);
            if (!plan.IsOk) return Result<long>.Fail(plan.Error!);
            AtomicFile.Write(outputApk, stream => plan.Value!.WriteTo(signable, stream));
            return CheckSaved(outputApk, files.Value!);
        }
        catch (OperationCanceledException)
        {
            return Result<long>.Fail("cancelled");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Result<long>.Fail($"cannot save the package: {exception.Message}");
        }
        finally
        {
            DeleteFolderQuietly(folder);
        }
    }

    private static Result<Dictionary<string, byte[]>> Files(string sourceApk, ApkChanges changes)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (changes.Library is not null || changes.Metadata is not null)
        {
            var opened = ApkArchive.Open(sourceApk);
            if (!opened.IsOk) return Result<Dictionary<string, byte[]>>.Fail(opened.Error!);
            using var archive = opened.Value!;
            if (changes.Library is not null)
            {
                string? entry = changes.LibraryEntry ?? archive.DefaultLibrary();
                if (entry is null) return Result<Dictionary<string, byte[]>>.Fail("the package has no arm64-v8a library");
                files[entry] = changes.Library;
            }
            if (changes.Metadata is not null)
            {
                string? entry = archive.MetadataEntry();
                if (entry is null) return Result<Dictionary<string, byte[]>>.Fail("the package has no global-metadata.dat");
                files[entry] = changes.Metadata;
            }
        }
        if (changes.Assets is not null)
            foreach (var (name, data) in changes.Assets) files[name] = data;
        return Result<Dictionary<string, byte[]>>.Ok(files);
    }

    private static Result<Dictionary<string, byte[]>> IntoContainers(string sourceApk, Dictionary<string, byte[]> files)
    {
        var opened = ApkArchive.Open(sourceApk);
        if (!opened.IsOk) return Result<Dictionary<string, byte[]>>.Fail(opened.Error!);
        using var archive = opened.Value!;
        var direct = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var nested = new Dictionary<string, Dictionary<string, byte[]>>(StringComparer.Ordinal);
        foreach (var (name, data) in files)
        {
            if (archive.ContainerOf(name) is not var (container, inner)) { direct[name] = data; continue; }
            if (!container.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                return Result<Dictionary<string, byte[]>>.Fail($"{inner} is inside {container}, and only files inside a nested .zip can be saved; extract {container} and open it on its own");
            if (!nested.TryGetValue(container, out var inside)) nested[container] = inside = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            inside[inner] = data;
        }
        foreach (var (container, inside) in nested)
        {
            var original = archive.Read(container);
            if (!original.IsOk) return Result<Dictionary<string, byte[]>>.Fail(original.Error!);
            var rewritten = NestedZip.Replace(original.Value!, inside);
            if (!rewritten.IsOk) return Result<Dictionary<string, byte[]>>.Fail(rewritten.Error!);
            direct[container] = rewritten.Value!;
        }
        return Result<Dictionary<string, byte[]>>.Ok(direct);
    }

    private static Result<Planned> Plan(string sourceApk, Dictionary<string, byte[]> files, string folder)
    {
        using var zip = ZipFile.OpenRead(sourceApk);
        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        var extras = new List<(string Name, byte[] Data)>();
        foreach (var (name, data) in files)
        {
            if (name.EndsWith('/') || name.StartsWith("META-INF/", StringComparison.Ordinal))
                return Result<Planned>.Fail($"{name} is in META-INF or a folder, and cannot be saved");
            if (zip.GetEntry(name) is null)
            {
                extras.Add((name, data));
                continue;
            }
            string path = Path.Combine(folder, Guid.NewGuid().ToString("N"));
            File.WriteAllBytes(path, data);
            replacements[name] = path;
        }
        return Result<Planned>.Ok(new Planned(replacements, extras));
    }

    private static Result<List<(string Name, byte[] Digest)>> ContentDigests(string sourceApk, IReadOnlyDictionary<string, string> replacements, IReadOnlyList<(string Name, byte[] Data)> extras)
    {
        using var zip = ZipFile.OpenRead(sourceApk);
        var digests = new List<(string Name, byte[] Digest)>();
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/') || entry.FullName.StartsWith("META-INF/", StringComparison.Ordinal)) continue;
            digests.Add((entry.FullName, replacements.TryGetValue(entry.FullName, out var path) ? FileDigest(path) : ApkSigner.Sha256(entry)));
        }
        foreach (var (name, data) in extras) digests.Add((name, SHA256.HashData(data)));
        return Result<List<(string Name, byte[] Digest)>>.Ok(digests);
    }

    private static byte[] FileDigest(string path)
    {
        using var file = File.OpenRead(path);
        return SHA256.HashData(file);
    }

    private static Result<long> CheckSaved(string outputApk, IReadOnlyDictionary<string, byte[]> files)
    {
        var status = ApkSignatureVerifier.Verify(outputApk);
        if (!status.IsOk)
        {
            DeleteQuietly(outputApk);
            return Result<long>.Fail(status.Error!);
        }
        if (!status.Value!.Complete)
        {
            DeleteQuietly(outputApk);
            return Result<long>.Fail($"signature check failed: {status.Value.Problem}");
        }
        using var zip = ZipFile.OpenRead(outputApk);
        foreach (var (name, data) in files)
        {
            var entry = zip.GetEntry(name);
            if (entry is null || !SameBytes(entry, data))
            {
                DeleteQuietly(outputApk);
                return Result<long>.Fail($"{name} in the saved package does not match the file it replaces");
            }
        }
        return Result<long>.Ok(new FileInfo(outputApk).Length);
    }

    private static bool SameBytes(ZipArchiveEntry entry, byte[] data)
    {
        if (entry.Length != data.Length) return false;
        using var stream = entry.Open();
        var actual = new byte[data.Length];
        stream.ReadExactly(actual);
        return actual.AsSpan().SequenceEqual(data);
    }

    private static void DeleteQuietly(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static void DeleteFolderQuietly(string folder)
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    private sealed record Planned(IReadOnlyDictionary<string, string> Replacements, IReadOnlyList<(string Name, byte[] Data)> Extras);
}
