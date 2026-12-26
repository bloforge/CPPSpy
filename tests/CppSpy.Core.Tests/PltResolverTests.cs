using System.Buffers.Binary;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class PltResolverTests
{
    private const uint Nop = 0xD503201F;

    private static BinaryImage Image(params uint[] words)
    {
        var raw = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), words[i]);
        return new BinaryImage
        {
            Path = "test.so",
            Sections = Array.Empty<Section>(),
            Segments = new[] { new Segment("LOAD", 0x1000, 0, (ulong)raw.Length, (ulong)raw.Length, "R-X") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            GotSlots = new Dictionary<ulong, Symbol> { [0x1008] = new Symbol("puts", 0, 0, SymbolKind.Function) },
        };
    }

    [Fact]
    public void StubEndsAtItsRegisterJump()
    {
        var stubs = PltResolver.Resolve(Image(0x90000010, 0xF9400611, 0x91002210, 0xD61F0220, Nop, Nop));

        var stub = Assert.Single(stubs);
        Assert.Equal("puts@plt", stub.Name);
        Assert.Equal(0x1000UL, stub.Addr);
        Assert.Equal(16UL, stub.Size);
    }

    [Fact]
    public void GotLoadWithoutNearbyJumpIsNotAStub()
    {
        Assert.Empty(PltResolver.Resolve(Image(0x90000010, 0xF9400611, Nop, Nop, Nop, Nop, Nop, Nop, Nop, Nop, 0xD61F0220)));
    }
}
