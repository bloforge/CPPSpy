using System.Buffers.Binary;
using CppSpy.Core.Analysis;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class FunctionFinderTests
{
    [Fact]
    public void FindsBtiEntriesWithoutSplittingTheirPrologueSequences()
    {
        uint[] instructions =
        [
            0xD503245F,
            0xD503233F,
            0xA9BF7BFD,
            0xD65F03C0,
            0xD503249F,
            0xD10043FF,
            0xA9007BFD,
            0xD65F03C0
        ];
        byte[] raw = new byte[instructions.Length * sizeof(uint)];
        for (int i = 0; i < instructions.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * sizeof(uint)), instructions[i]);

        var image = new BinaryImage
        {
            Path = "bti-fixture.so",
            BaseAddr = 0x1000,
            Sections =
            [
                new Section(".text", 0x1000, 0, (ulong)raw.Length, "PROGBITS", "AX")
            ],
            Segments =
            [
                new Segment("LOAD", 0x1000, 0, (ulong)raw.Length, (ulong)raw.Length, "R-X")
            ],
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            DefinedSymbols = Array.Empty<Symbol>()
        };

        var functions = FunctionFinder.Find(image);

        Assert.Collection(functions,
            first =>
            {
                Assert.Equal(0x1000UL, first.Addr);
                Assert.Equal(16UL, first.Size);
            },
            second =>
            {
                Assert.Equal(0x1010UL, second.Addr);
                Assert.Equal(16UL, second.Size);
            });
    }
}
