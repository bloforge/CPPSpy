using System.Buffers.Binary;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class ComplexityReportTests
{
    private const ulong Base = 0x100000;

    private static BinaryImage Image()
    {
        uint[] words = { 0xB4000080, 0x91000421, 0xF1000400, 0x54FFFFC1, 0x94000002, 0xD65F03C0, 0xD65F03C0 };
        var raw = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), words[i]);
        var xRefs = new XRefIndex();
        xRefs.Add(Base + 16, Base + 24, XRefKind.Call);
        xRefs.Freeze();
        return new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = Array.Empty<Section>(),
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)raw.Length, (ulong)raw.Length, "RX") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Functions = new List<Function>
            {
                new() { Addr = Base, Size = 24, Name = "native_loop" },
                new() { Addr = Base + 24, Size = 4, Name = "leaf", Demangled = "Player.Update", Il2CppMethod = 3 },
            },
            XRefs = xRefs,
        };
    }

    [Fact]
    public void CountsBlocksComplexityAndLoopsOfABranchAndALoop()
    {
        var row = ComplexityReport.Build(Image()).Single(row => row.Addr == Base);

        Assert.Equal("native_loop", row.Name);
        Assert.Equal(24UL, row.Size);
        Assert.Equal(6, row.Instructions);
        Assert.Equal(3, row.Blocks);
        Assert.Equal(3, row.Complexity);
        Assert.Equal(1, row.Loops);
        Assert.Equal(0, row.Callers);
        Assert.Equal(1, row.Callees);
        Assert.False(row.Managed);
    }

    [Fact]
    public void UsesTheManagedNameAndCountsCallers()
    {
        var row = ComplexityReport.Build(Image()).Single(row => row.Addr == Base + 24);

        Assert.Equal("Player.Update", row.Name);
        Assert.Equal(1, row.Blocks);
        Assert.Equal(1, row.Complexity);
        Assert.Equal(0, row.Loops);
        Assert.Equal(1, row.Callers);
        Assert.True(row.Managed);
    }

    [Fact]
    public void CsvHasOneLinePerFunction()
    {
        var lines = ComplexityReport.Csv(ComplexityReport.Build(Image())).Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("address,name,size,instructions,blocks,complexity,loops,callers,callees,managed", lines[0]);
        Assert.Equal("0x100000,native_loop,24,6,3,3,1,0,1,no", lines[1]);
        Assert.Equal("0x100018,Player.Update,4,1,1,1,0,1,0,yes", lines[2]);
    }

    [Fact]
    public void StopsWhenCancelled()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.ThrowsAny<OperationCanceledException>(() => ComplexityReport.Build(Image(), cancel.Token));
    }
}
