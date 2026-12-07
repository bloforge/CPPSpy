using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class SearchIndexTests
{
    private static BinaryImage Image(int functionCount)
    {
        var functions = new List<Function>();
        for (int i = 0; i < functionCount; i++)
            functions.Add(new Function { Addr = 0x100000UL + (ulong)i * 16, Size = 16, Name = $"fn_{i}" });
        return new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = Array.Empty<Segment>(),
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = Array.Empty<byte>(),
            Functions = functions,
        };
    }

    [Fact]
    public void FindsEveryRowAcrossFullAndPartialBatches()
    {
        using var index = new SearchIndex();
        index.Build(Image(150));

        var hits = index.Search("fn_14");

        Assert.Equal(11, hits.Count(h => h.Kind == HitKind.Symbol));
        Assert.Contains(hits, h => h.Addr == 0x100000UL + 149UL * 16 && h.Text == "fn_149");
        Assert.Contains(hits, h => h.Addr == 0x100000UL + 14UL * 16 && h.Text == "fn_14");
    }

    [Fact]
    public void ExactNamesComeFirstAndCaseIsIgnored()
    {
        using var index = new SearchIndex();
        index.Build(Image(40000));

        var hits = index.Search("FN_14", limit: 3);

        Assert.Equal(new[] { "fn_14", "fn_140", "fn_141" }, hits.Select(hit => hit.Text));
    }

    [Fact]
    public void ShortQueriesAreFound()
    {
        using var index = new SearchIndex();
        index.Build(Image(20));

        Assert.Equal(20, index.Search("n_").Count);
        Assert.Empty(index.Search("n_", new HashSet<HitKind> { HitKind.String }));
    }

    [Fact]
    public void FindsRowsAddedAfterBuild()
    {
        using var index = new SearchIndex();
        index.Build(Image(3));
        index.Add(HitKind.Comment, 0x200000UL, "decoded table");

        var hits = index.Search("decoded table", new HashSet<HitKind> { HitKind.Comment });

        Assert.Equal(new[] { new SearchHit(HitKind.Comment, 0x200000UL, "decoded table") }, hits);
    }
}
