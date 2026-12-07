using System.Buffers.Binary;
using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class A64LiteralTests
{
    private const ulong Base = 0x100000;

    [Theory]
    [InlineData(0x18000043u)]
    [InlineData(0x58000043u)]
    [InlineData(0x98000043u)]
    [InlineData(0xD8000043u)]
    [InlineData(0x1C000043u)]
    [InlineData(0x5C000043u)]
    [InlineData(0x9C000043u)]
    public void RecognizesEveryLiteralLoadForm(uint word) => Assert.True(A64.IsLiteralLoad(word));

    [Theory]
    [InlineData(0x10000000u)]
    [InlineData(0x90000000u)]
    [InlineData(0x14000000u)]
    [InlineData(0x54000040u)]
    [InlineData(0x34000000u)]
    [InlineData(0xF9400000u)]
    [InlineData(0xF8400000u)]
    [InlineData(0xD503201Fu)]
    public void IgnoresOtherEncodings(uint word) => Assert.False(A64.IsLiteralLoad(word));

    [Theory]
    [InlineData(0x98000043u)]
    [InlineData(0xD8000043u)]
    [InlineData(0x1C000043u)]
    [InlineData(0x5C000043u)]
    [InlineData(0x9C000043u)]
    public void IntegerOnlyPredicateStillRejectsTheNewForms(uint word) => Assert.False(A64.IsLdrLiteral(word));

    [Fact]
    public void LiteralTargetIsFourBytesPerImm19Step() =>
        Assert.Equal(0x1008ul, A64.LdrLiteralTarget(0x1000, 0x58000043));

    [Fact]
    public void LiteralTargetSignExtendsBackwardOffsets() =>
        Assert.Equal(0xFFCul, A64.LdrLiteralTarget(0x1000, 0x58FFFFE3));

    [Theory]
    [InlineData(0x18000043u)]
    [InlineData(0x58000043u)]
    [InlineData(0x98000043u)]
    [InlineData(0xD8000043u)]
    [InlineData(0x1C000043u)]
    [InlineData(0x5C000043u)]
    [InlineData(0x9C000043u)]
    public void XRefBuilderRecordsADataReferenceForEveryLiteralLoadForm(uint word)
    {
        var index = XRefBuilder.Build(Image(word));
        Assert.Contains(index.To(Base + 8), xRef => xRef.Src == Base && xRef.Kind == XRefKind.Data);
    }

    private static BinaryImage Image(uint literalLoad)
    {
        var raw = new byte[12];
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(0), literalLoad);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(4), 0xD65F03C0);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(8), 0x3F800000);
        return new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)raw.Length, (ulong)raw.Length, "RX") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Functions = new List<Function> { new Function { Addr = Base, Size = 8, Name = "f" } },
        };
    }
}
