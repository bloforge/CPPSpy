using CppSpy.Core;

namespace CppSpy.Core.Tests;

public class XRefIndexMergeTests
{
    private static List<XRef> RandomReferences(Random random, int count)
    {
        var references = new List<XRef>(count);
        for (int i = 0; i < count; i++)
        {
            ulong source = 0x100000UL + (ulong)random.Next(400) * 4;
            ulong destination = 0x200000UL + (ulong)random.Next(120) * 8;
            references.Add(new XRef(source, destination, (XRefKind)random.Next(3)));
        }
        return references;
    }

    private static XRefIndex Frozen(IEnumerable<XRef> references)
    {
        var index = new XRefIndex();
        foreach (var reference in references) index.Add(reference);
        index.Freeze();
        return index;
    }

    private static void AssertSameAsReference(List<XRef> references, XRefIndex merged)
    {
        Assert.Equal(references.Count, merged.Count);
        foreach (ulong source in references.Select(r => r.Src).Distinct())
            Assert.Equal(Sorted(references.Where(r => r.Src == source)), Sorted(merged.From(source)));
        foreach (ulong destination in references.Select(r => r.Dst).Distinct())
            Assert.Equal(Sorted(references.Where(r => r.Dst == destination)), Sorted(merged.To(destination)));
    }

    private static List<XRef> Sorted(IEnumerable<XRef> references) =>
        references.OrderBy(r => r.Src).ThenBy(r => r.Dst).ThenBy(r => r.Kind).ToList();

    [Fact]
    public void MergingContiguousSourceRangesMatchesReference()
    {
        var random = new Random(11);
        var references = RandomReferences(random, 6000);
        var bySource = references.OrderBy(r => r.Src).ToList();
        var parts = new List<XRefIndex>();
        int size = (bySource.Count + 6) / 7;
        for (int start = 0; start < bySource.Count; start += size)
            parts.Add(Frozen(bySource.Skip(start).Take(size)));

        AssertSameAsReference(references, XRefIndex.Merge(parts));
    }

    [Fact]
    public void MergingInterleavedPartsMatchesReference()
    {
        var random = new Random(12);
        var references = RandomReferences(random, 6000);
        var parts = Enumerable.Range(0, 5)
            .Select(part => Frozen(references.Where((_, i) => i % 5 == part)))
            .ToList();

        AssertSameAsReference(references, XRefIndex.Merge(parts));
    }

    [Fact]
    public void MergingNoPartsGivesEmptyIndex()
    {
        var merged = XRefIndex.Merge(new List<XRefIndex>());

        Assert.Equal(0, merged.Count);
        Assert.Empty(merged.From(0x100000));
        Assert.Empty(merged.To(0x200000));
    }
}
