using System.IO.Compression;
using System.Security.Cryptography;
using CppSpy.Core.Assets;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Apk;

public static class ApkSaver
{
    public static Result<long> Save(string sourceApk, string outputApk, ApkChanges changes, ApkSigningKey key, CancellationToken token = default)
    {
        if (Path.GetFullPath(sourceApk) == Path.GetFullPath(outputApk)) return Result<long>.Fail("the new package must be a different file");
        string folder = Path.Combine(Path.GetTempPath(), "cppspy-apk-save-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(folder);
            var replacements = Replacements(sourceApk, changes);
            if (!replacements.IsOk) return Result<long>.Fail(replacements.Error!);
            var digests = ContentDigests(sourceApk, replacements.Value!);
            if (!digests.IsOk) return Result<long>.Fail(digests.Error!);
            var manifest = ApkSigner.ManifestFiles(digests.Value!, key, DateTime.Now);
            if (!manifest.IsOk) return Result<long>.Fail(manifest.Error!);
            string signable = Path.Combine(folder, "signable.apk");
            var rewritten = ApkRewriter.Write(sourceApk, signable, replacements.Value!, token, keepCompression: true, manifest.Value);
            if (!rewritten.IsOk) return Result<long>.Fail(rewritten.Error!);
            var plan = ApkSigner.Plan(signable, key);
            if (!plan.IsOk) return Result<long>.Fail(plan.Error!);
            AtomicFile.Write(outputApk, stream => plan.Value!.WriteTo(signable, stream));
            return CheckSaved(outputApk, replacements.Value!);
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

    private static Result<Dictionary<string, string>> Replacements(string sourceApk, ApkChanges changes)
    {
        var replacements = new Dictionary<string, string>(StringComparer.Ordinal);
        var opened = ApkArchive.Open(sourceApk);
        if (!opened.IsOk) return Result<Dictionary<string, string>>.Fail(opened.Error!);
        using (var archive = opened.Value!)
        {
            if (changes.Library is not null)
            {
                string? entry = changes.LibraryEntry ?? archive.DefaultLibrary();
                if (entry is null) return Result<Dictionary<string, string>>.Fail("the package has no arm64-v8a library");
                replacements[entry] = changes.Library;
            }
            if (changes.Metadata is not null)
            {
                string? entry = archive.MetadataEntry();
                if (entry is null) return Result<Dictionary<string, string>>.Fail("the package has no global-metadata.dat");
                replacements[entry] = changes.Metadata;
            }
        }
        if (changes.Assets is not null)
            foreach (var (name, path) in changes.Assets) replacements[name] = path;
        return Result<Dictionary<string, string>>.Ok(replacements);
    }

    private static Result<List<(string Name, byte[] Digest)>> ContentDigests(string sourceApk, IReadOnlyDictionary<string, string> replacements)
    {
        using var zip = ZipFile.OpenRead(sourceApk);
        foreach (string name in replacements.Keys)
            if (zip.GetEntry(name) is null) return Result<List<(string Name, byte[] Digest)>>.Fail($"{name} is not a file in the package");
        var digests = new List<(string Name, byte[] Digest)>();
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/') || entry.FullName.StartsWith("META-INF/", StringComparison.Ordinal)) continue;
            digests.Add((entry.FullName, replacements.TryGetValue(entry.FullName, out var path) ? FileDigest(path) : ApkSigner.Sha256(entry)));
        }
        return Result<List<(string Name, byte[] Digest)>>.Ok(digests);
    }

    private static byte[] FileDigest(string path)
    {
        using var file = File.OpenRead(path);
        return SHA256.HashData(file);
    }

    private static Result<long> CheckSaved(string outputApk, IReadOnlyDictionary<string, string> replacements)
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
        foreach (var (name, path) in replacements)
        {
            var entry = zip.GetEntry(name);
            if (entry is null || !SameBytes(entry, path))
            {
                DeleteQuietly(outputApk);
                return Result<long>.Fail($"{name} in the saved package does not match the file it replaces");
            }
        }
        return Result<long>.Ok(new FileInfo(outputApk).Length);
    }

    private static bool SameBytes(ZipArchiveEntry entry, string path)
    {
        if (entry.Length != new FileInfo(path).Length) return false;
        using var saved = entry.Open();
        using var file = File.OpenRead(path);
        var left = new byte[1 << 16];
        var right = new byte[1 << 16];
        while (true)
        {
            int read = saved.ReadAtLeast(left, left.Length, throwOnEndOfStream: false);
            int other = file.ReadAtLeast(right, right.Length, throwOnEndOfStream: false);
            if (read != other || !left.AsSpan(0, read).SequenceEqual(right.AsSpan(0, other))) return false;
            if (read == 0) return true;
        }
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
}
