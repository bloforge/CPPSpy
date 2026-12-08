using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace CppSpy.Core.Assets;

public sealed record SizeLine(string Name, int Count, long Bytes, long Wasted, string File, long PathId, string TypeName);

public sealed record SizeReport(IReadOnlyList<SizeLine> ByType, IReadOnlyList<SizeLine> ByFile, IReadOnlyList<SizeLine> Largest, IReadOnlyList<SizeLine> Duplicates, int Objects, long TotalBytes);

public static class AssetSizeReport
{
    public const int DefaultTop = 200;

    private const int ProgressEvery = 256;

    public static SizeReport Build(IReadOnlyList<AssetRow> rows, IProgress<int>? progress, CancellationToken token, int top = DefaultTop)
    {
        long total = rows.Sum(row => (long)row.Object.Size);
        var byType = rows.GroupBy(row => row.TypeName, StringComparer.Ordinal)
            .Select(group => new SizeLine(group.Key, group.Count(), group.Sum(row => (long)row.Object.Size), 0, "", 0, group.Key))
            .OrderByDescending(line => line.Bytes).ThenBy(line => line.Name, StringComparer.Ordinal).ToList();
        var byFile = rows.GroupBy(row => row.File, StringComparer.OrdinalIgnoreCase)
            .Select(group => new SizeLine(group.Key, group.Count(), group.Sum(row => (long)row.Object.Size), 0, group.Key, 0, ""))
            .OrderByDescending(line => line.Bytes).ThenBy(line => line.Name, StringComparer.OrdinalIgnoreCase).ToList();
        var largest = rows.OrderByDescending(row => row.Object.Size).ThenBy(row => row.File, StringComparer.OrdinalIgnoreCase).ThenBy(row => row.Object.PathId)
            .Take(Math.Max(0, top))
            .Select(row => new SizeLine(row.Name, 1, row.Object.Size, 0, row.File, row.Object.PathId, row.TypeName))
            .ToList();
        var duplicates = Duplicates(rows, progress, token);
        token.ThrowIfCancellationRequested();
        return new SizeReport(byType, byFile, largest, duplicates, rows.Count, total);
    }

    private static List<SizeLine> Duplicates(IReadOnlyList<AssetRow> rows, IProgress<int>? progress, CancellationToken token)
    {
        var sameSize = rows.Where(row => row.Object.Size > 0)
            .GroupBy(row => row.Object.Size)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group)
            .ToList();
        var hashes = new ConcurrentBag<(AssetRow Row, string Hash)>();
        int done = 0;
        var options = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Environment.ProcessorCount };
        Parallel.ForEach(sameSize, options, row =>
        {
            if (row.Serialized.ObjectBytes(row.Object) is { IsOk: true } bytes)
                hashes.Add((row, Convert.ToHexString(SHA256.HashData(bytes.Value!))));
            int count = Interlocked.Increment(ref done);
            if (count % ProgressEvery == 0) progress?.Report(count);
        });
        token.ThrowIfCancellationRequested();
        return hashes.GroupBy(item => (item.Row.Object.Size, item.Hash))
            .Where(group => group.Count() > 1)
            .SelectMany(group =>
            {
                long size = group.Key.Size;
                int count = group.Count();
                return group.OrderBy(item => item.Row.File, StringComparer.OrdinalIgnoreCase).ThenBy(item => item.Row.Object.PathId)
                    .Select(item => new SizeLine(group.Key.Hash[..16], count, size, size * (count - 1), item.Row.File, item.Row.Object.PathId, item.Row.TypeName));
            })
            .OrderByDescending(line => line.Wasted).ThenBy(line => line.Name, StringComparer.Ordinal).ThenBy(line => line.File, StringComparer.OrdinalIgnoreCase).ThenBy(line => line.PathId)
            .ToList();
    }
}
