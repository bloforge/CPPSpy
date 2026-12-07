using System.Buffers.Binary;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class FunctionFinderTests
{
    private const ulong Base = 0x100000;
    private const uint Nop = 0xD503201F;
    private const uint StpFpLr = 0xA9807BFD;

    private static BinaryImage Image(uint[] words, params Symbol[] symbols)
    {
        var raw = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), words[i]);
        return new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = new[] { new Section(".text", Base, 0, (ulong)raw.Length, "PROGBITS", "AX") },
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)raw.Length, (ulong)raw.Length, "RX") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            DefinedSymbols = symbols,
            Raw = raw,
        };
    }

    private static uint[] Nops(int count) => Enumerable.Repeat(Nop, count).ToArray();

    private static (ulong Addr, ulong Size)[] Spans(BinaryImage image) =>
        FunctionFinder.Find(image).Select(f => (f.Addr, f.Size)).ToArray();

    [Fact]
    public void FindsPrologueAndBranchTarget()
    {
        var words = Nops(12);
        words[0] = StpFpLr;
        words[2] = 0x94000004;

        Assert.Equal(new[] { (Base, 24UL), (Base + 24, 24UL) }, Spans(Image(words)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    public void ChunkBoundaryDoesNotChangeFoundFunctions(int chunkWords)
    {
        var words = Nops(12);
        words[0] = StpFpLr;
        words[2] = 0x94000004;

        var found = FunctionFinder.Find(Image(words), chunkWords).Select(f => (f.Addr, f.Size)).ToArray();

        Assert.Equal(new[] { (Base, 24UL), (Base + 24, 24UL) }, found);
    }

    [Fact]
    public void CandidateThatIsAlsoBranchTargetIsListedOnce()
    {
        var words = Nops(12);
        words[0] = StpFpLr;
        words[2] = 0x94000004;
        words[6] = StpFpLr;

        Assert.Equal(new[] { (Base, 24UL), (Base + 24, 24UL) }, Spans(Image(words)));
    }

    [Fact]
    public void FoundFunctionsAreSortedAroundKnownSymbols()
    {
        var words = Nops(12);
        words[0] = StpFpLr;
        words[6] = StpFpLr;
        var image = Image(words, new Symbol("named", Base + 8, 8, SymbolKind.Function));

        Assert.Equal(new[] { (Base, 8UL), (Base + 8, 8UL), (Base + 24, 24UL) }, Spans(image));
    }

    [Fact]
    public void BranchTargetOutsideTheSectionIsIgnored()
    {
        var words = Nops(4);
        words[0] = 0x94000000 | 0x3FFFFF;

        Assert.Empty(FunctionFinder.Find(Image(words)));
    }
}
