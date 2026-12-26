using System.IO.Compression;

namespace CppSpy.Core.Packages;

internal static class NestedZip
{
    public static Result<byte[]> Replace(byte[] zip, IReadOnlyDictionary<string, byte[]> files)
    {
        try
        {
            using var source = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
            var output = new MemoryStream(zip.Length);
            var missing = new HashSet<string>(files.Keys, StringComparer.Ordinal);
            using (var target = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
                foreach (var entry in source.Entries)
                {
                    var copy = target.CreateEntry(entry.FullName, LevelOf(entry));
                    copy.LastWriteTime = entry.LastWriteTime;
                    copy.ExternalAttributes = entry.ExternalAttributes;
                    copy.Comment = entry.Comment;
                    using var to = copy.Open();
                    if (files.TryGetValue(entry.FullName, out var data))
                    {
                        missing.Remove(entry.FullName);
                        to.Write(data);
                        continue;
                    }
                    using var from = entry.Open();
                    from.CopyTo(to);
                }
            return missing.Count == 0 ? Result<byte[]>.Ok(output.ToArray()) : Result<byte[]>.Fail($"{missing.First()} is not in the zip");
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException)
        {
            return Result<byte[]>.Fail($"cannot rewrite the zip: {exception.Message}");
        }
    }

    private static CompressionLevel LevelOf(ZipArchiveEntry entry) =>
        entry.Length > 0 && entry.CompressedLength == entry.Length ? CompressionLevel.NoCompression : CompressionLevel.Optimal;
}
