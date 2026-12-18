using System.Security.Cryptography;

namespace CppSpy.Core.Assets;

public static class AssetComparison
{
    public static IReadOnlyList<AssetDiffLine> Compare(IReadOnlyList<AssetRow> left, IReadOnlyList<AssetRow> right, CancellationToken token)
    {
        var leftItems = left.Select(Item).ToList();
        var rightItems = right.Select(Item).ToList();
        var leftHashes = new string?[left.Count];
        var rightHashes = new string?[right.Count];
        bool SameContent(int leftIndex, int rightIndex)
        {
            string? leftHash = Digest(left[leftIndex], leftHashes, leftIndex);
            return leftHash is not null && leftHash == Digest(right[rightIndex], rightHashes, rightIndex);
        }
        return AssetMatcher.Match(leftItems, rightItems, SameContent, token)
            .Select(pair => Line(pair, left, right))
            .OrderBy(line => line.Status)
            .ThenBy(line => line.TypeName, StringComparer.Ordinal)
            .ThenBy(line => line.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static AssetMatcher.Item Item(AssetRow row) => new(row.TypeName, row.Name, row.File, row.Object.PathId, row.Object.Size);

    private static string? Digest(AssetRow row, string?[] cache, int index)
    {
        cache[index] ??= row.Serialized.ObjectBytes(row.Object) is { IsOk: true } bytes
            ? Convert.ToHexString(SHA256.HashData(bytes.Value!))
            : null;
        return cache[index];
    }

    private static AssetDiffLine Line(AssetMatcher.Pair pair, IReadOnlyList<AssetRow> left, IReadOnlyList<AssetRow> right)
    {
        var before = pair.Left >= 0 ? left[pair.Left] : null;
        var after = pair.Right >= 0 ? right[pair.Right] : null;
        var source = (before ?? after)!;
        return new AssetDiffLine(pair.Status, source.TypeName, source.Name,
            before?.File ?? "", before?.Object.PathId, before?.Object.Size ?? 0,
            after?.File ?? "", after?.Object.PathId, after?.Object.Size ?? 0);
    }
}
