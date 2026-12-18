namespace CppSpy.Core.Assets;

internal static class AssetMatcher
{
    internal readonly record struct Item(string TypeName, string Name, string File, long PathId, long Size);

    internal readonly record struct Pair(AssetDiffStatus Status, int Left, int Right);

    internal static IReadOnlyList<Pair> Match(IReadOnlyList<Item> left, IReadOnlyList<Item> right, Func<int, int, bool> sameContent, CancellationToken token)
    {
        var pairs = new List<Pair>();
        var unmatched = Keys(right).ToDictionary(key => (key.TypeName, key.Name, key.Occurrence), key => key.Index);
        foreach (var key in Keys(left))
        {
            token.ThrowIfCancellationRequested();
            if (!unmatched.Remove((key.TypeName, key.Name, key.Occurrence), out int rightIndex))
            {
                pairs.Add(new Pair(AssetDiffStatus.Removed, key.Index, -1));
                continue;
            }
            bool same = left[key.Index].Size == right[rightIndex].Size && sameContent(key.Index, rightIndex);
            pairs.Add(new Pair(same ? AssetDiffStatus.Same : AssetDiffStatus.Changed, key.Index, rightIndex));
        }
        pairs.AddRange(unmatched.Values.Select(index => new Pair(AssetDiffStatus.Added, -1, index)));
        return pairs;
    }

    private static List<(string TypeName, string Name, int Occurrence, int Index)> Keys(IReadOnlyList<Item> items)
    {
        var seen = new Dictionary<(string, string), int>();
        return items
            .Select((item, index) => (item, index))
            .OrderBy(entry => entry.item.File, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.item.PathId)
            .Select(entry =>
            {
                var group = (entry.item.TypeName, entry.item.Name);
                seen.TryGetValue(group, out int occurrence);
                seen[group] = occurrence + 1;
                return (entry.item.TypeName, entry.item.Name, occurrence, entry.index);
            })
            .ToList();
    }
}
