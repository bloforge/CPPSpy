using System.Buffers.Binary;
using CppSpy.Core;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class XRefBuilderTests
{
    private const ulong Base = 0x100000;
    private const uint Nop = 0xD503201F;
    private const uint BlForwardFourWords = 0x94000004;

    private static BinaryImage Chain(int functionCount)
    {
        var raw = new byte[functionCount * 16];
        var functions = new List<Function>();
        for (int i = 0; i < functionCount; i++)
        {
            ulong addr = Base + (ulong)i * 16;
            uint first = i + 1 < functionCount ? BlForwardFourWords : Nop;
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 16), first);
            for (int word = 1; word < 4; word++) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 16 + word * 4), Nop);
            functions.Add(new Function { Addr = addr, Size = 16, Name = $"f{i}" });
        }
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

    [Fact]
    public void BuildsOneCallReferencePerBranchLinkAcrossManyFunctions()
    {
        const int count = 1000;
        var index = XRefBuilder.Build(Chain(count));

        Assert.Equal(count - 1, index.Count);
        for (int i = 0; i + 1 < count; i++)
        {
            ulong source = Base + (ulong)i * 16;
            ulong destination = source + 16;
            Assert.Equal(new[] { new XRef(source, destination, XRefKind.Call) }, index.From(source));
            Assert.Equal(new[] { new XRef(source, destination, XRefKind.Call) }, index.To(destination));
        }
        Assert.Empty(index.From(Base + (ulong)(count - 1) * 16));
    }

    [Fact]
    public void ReturnsEmptyIndexForImageWithoutFunctions()
    {
        var image = Chain(1);
        image.Functions = new List<Function>();

        var index = XRefBuilder.Build(image);

        Assert.Equal(0, index.Count);
    }

    [Fact]
    public void StopsWhenCancellationIsRequested()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        Assert.Throws<OperationCanceledException>(() => XRefBuilder.Build(Chain(64), cancellation.Token));
    }
}
