using System.Buffers.Binary;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class HookCaveReplacementTests
{
    private const uint Nop = 0xD503201F;
    private const uint Ret = 0xD65F03C0;
    private const ulong SlotAddress = 0x11000;

    private static BinaryImage Image() => new()
    {
        Path = "libil2cpp.so",
        Sections = Array.Empty<Section>(),
        Segments = new[] { new Segment("LOAD", 0x1000, 0, 64, 64, "RX") },
        Imports = Array.Empty<Symbol>(),
        Exports = Array.Empty<Symbol>(),
        Raw = new byte[64],
    };

    private static CustomHook Hook(string text) => new(0, 0x1000, "Method", text, new byte[16], Replace: true);

    private static uint[] Words(byte[] bytes)
    {
        var words = new uint[bytes.Length / 4];
        for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4));
        return words;
    }

    [Fact]
    public void EntryJumpsToTheStartOfTheSlotAndTheCodeLivesThere()
    {
        var built = HookCave.Build(Image(), Hook("mov x0, #1\nret"));
        Assert.True(built.IsOk, built.Error);
        Assert.Equal(new uint[] { 0x58000051, 0xD61F0220, (uint)SlotAddress, 0 }, Words(built.Value!.Entry));
        Assert.Equal(HookCave.SlotSize, (ulong)built.Value.Code.Length);
        Assert.Equal(new uint[] { 0xD2800020, Ret }, Words(built.Value.Code)[..2]);
    }

    [Fact]
    public void LabelsAndAdrResolveAgainstTheSlotAddress()
    {
        var built = HookCave.Build(Image(), Hook("adr x0, here\nret\nhere:\nnop\nret"));
        Assert.True(built.IsOk, built.Error);
        Assert.Equal(new[] { 0x10000040u, Ret, Nop, Ret }, Words(built.Value!.Code)[..4]);
    }

    [Fact]
    public void BranchToAnotherLabelEndingTheCodeIsAccepted()
    {
        var built = HookCave.Build(Image(), Hook("nop\nb 0x1000"));
        Assert.True(built.IsOk, built.Error);
    }

    [Theory]
    [InlineData("nop\nbl 0x1000")]
    [InlineData("nop\nblr x8")]
    [InlineData("nop\nbrk #1")]
    public void CodeEndingInACallThatDoesNotReturnIsAccepted(string text)
    {
        var built = HookCave.Build(Image(), Hook(text));
        Assert.True(built.IsOk, built.Error);
    }

    [Fact]
    public void CodeThatFallsOffTheEndIsRefused()
    {
        var built = HookCave.Build(Image(), Hook("mov x0, #1"));
        Assert.False(built.IsOk);
        Assert.Contains("must end with ret", built.Error);
    }

    [Fact]
    public void CodeLongerThanTheSlotIsRefused()
    {
        string text = string.Join('\n', Enumerable.Repeat("nop", 256)) + "\nret";
        var built = HookCave.Build(Image(), Hook(text));
        Assert.False(built.IsOk);
        Assert.StartsWith("edited code is too long (1028 bytes", built.Error);
    }

    [Fact]
    public void CodeThatFillsTheSlotExactlyIsAccepted()
    {
        string text = string.Join('\n', Enumerable.Repeat("nop", 255)) + "\nret";
        Assert.True(HookCave.Build(Image(), Hook(text)).IsOk);
    }

    [Fact]
    public void CustomHookAcceptsLabelsAndComments()
    {
        var built = HookCave.Build(Image(), new CustomHook(0, 0x1000, "Method", "loop: nop // wait\nb loop", new byte[16]));
        Assert.True(built.IsOk, built.Error);
        Assert.Equal(new[] { Nop, 0x17FFFFFFu }, Words(built.Value!.Code)[64..66]);
    }

    [Fact]
    public void AssemblerErrorNamesItsLine()
    {
        var built = HookCave.Build(Image(), Hook("nop\nfrobnicate x0\nret"));
        Assert.False(built.IsOk);
        Assert.StartsWith("line 2:", built.Error);
    }
}
