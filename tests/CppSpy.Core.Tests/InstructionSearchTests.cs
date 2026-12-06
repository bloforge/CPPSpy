using System.Buffers.Binary;
using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class InstructionSearchTests
{
    private const ulong Base = 0x100000;

    private static BinaryImage Image(uint[] words, int functionWords)
    {
        var raw = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), words[i]);
        var functions = new List<Function>();
        for (int i = 0; i < words.Length; i += functionWords)
            functions.Add(new Function { Addr = Base + (ulong)i * 4, Size = (ulong)Math.Min(functionWords, words.Length - i) * 4, Name = $"f{i}" });
        return new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)raw.Length, (ulong)raw.Length, "RX") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Functions = functions,
        };
    }

    private static uint[] MixedWords()
    {
        uint[] kinds =
        {
            0x94000000, 0x14000000, 0x54000000, 0x34000000, 0xB5000000, 0x36000000, 0xB7000000, 0x90000000, 0x10000000,
            0x18000000, 0x58000000, 0x98000000, 0xD8000000, 0x1C000000, 0x5C000000, 0x9C000000, 0xDC000000,
            0x52800000, 0xF9400000, 0xB9000000, 0x91000000, 0xA9000000, 0x1E200000,
        };
        var random = new Random(1);
        return Enumerable.Range(0, 20000).Select(i => i % 8 == 0 ? (uint)random.NextInt64(1L << 32) : kinds[i % kinds.Length] | (uint)random.Next(1 << 24)).ToArray();
    }

    [Theory]
    [InlineData("bl #0x")]
    [InlineData("ADRP x1")]
    [InlineData("tbnz")]
    [InlineData("ldr")]
    [InlineData("#0x10")]
    [InlineData("x0, #0x1")]
    [InlineData("ff")]
    [InlineData(".word")]
    [InlineData("w3")]
    public void MatchesTheSameInstructionsAsAFullDisassembly(string query)
    {
        var image = Image(MixedWords(), 1);
        var expected = image.Functions
            .SelectMany(function => Arm64Disassembler.Disassemble(image.ReadAt(function.Addr, 4)!.Value.Span, function.Addr))
            .Select(instruction => (instruction.Addr, Text: $"{instruction.Mnemonic} {instruction.OpStr}"))
            .Where(row => row.Text.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, InstructionSearch.Find(image, query, int.MaxValue).Select(hit => (hit.Addr, hit.Text)));
    }

    [Fact]
    public void StopsAtTheLimitInAddressOrder()
    {
        var hits = InstructionSearch.Find(Image(Enumerable.Repeat(A64.Nop, 1000).ToArray(), 7), "nop", 10);
        Assert.Equal(Enumerable.Range(0, 10).Select(i => Base + (ulong)i * 4), hits.Select(hit => hit.Addr));
    }

    [Fact]
    public void FindsPatchedInstructions()
    {
        var image = Image(Enumerable.Repeat(A64.Nop, 4).ToArray(), 4);
        Assert.Empty(InstructionSearch.Find(image, "ret"));
        Assert.True(Patcher.Apply(image, 8, new byte[] { 0xC0, 0x03, 0x5F, 0xD6 }).IsOk);
        Assert.Equal(Base + 8, Assert.Single(InstructionSearch.Find(image, "ret")).Addr);
    }

    [Fact]
    public void EmptyQueryFindsNothing() => Assert.Empty(InstructionSearch.Find(Image(new[] { A64.Nop }, 1), "  "));

    [Fact]
    public void StopsWhenCancelled() =>
        Assert.ThrowsAny<OperationCanceledException>(() => InstructionSearch.Find(Image(new[] { A64.Nop }, 1), "ret", 10, new CancellationToken(true)));
}
