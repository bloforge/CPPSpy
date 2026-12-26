using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64BodyTests
{
    private const uint Nop = 0xD503201F;
    private const uint Ret = 0xD65F03C0;

    private static byte[] Bytes(params uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
        return bytes;
    }

    private static uint[] Words(byte[] bytes)
    {
        var words = new uint[bytes.Length / 4];
        for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4));
        return words;
    }

    private static uint[] Assembled(string text, ulong address)
    {
        var result = Arm64Body.Assemble(text, address);
        Assert.True(result.IsOk, result.Error);
        return Words(result.Value!);
    }

    [Fact]
    public void ForwardBranchToLabelUsesItsOffset()
    {
        Assert.Equal(new[] { 0x14000002u, Nop, Ret }, Assembled("b end\nnop\nend:\nret", 0x1000));
    }

    [Fact]
    public void BackwardBranchOnSameLineAsLabel()
    {
        Assert.Equal(new[] { 0xD1000400u, 0xB5FFFFE0u }, Assembled("loop: sub x0, x0, #1\ncbnz x0, loop", 0x2000));
    }

    [Fact]
    public void TestBitBranchUsesLabel()
    {
        Assert.Equal(new[] { 0xB6400041u, Nop, Ret }, Assembled("tbz x1, #40, done\nnop\ndone:\nret", 0x1000));
    }

    [Fact]
    public void CommentsAndBlankLinesAreIgnored()
    {
        Assert.Equal(new[] { 0xD2800020u, Ret }, Assembled("// frame\n\n  mov x0, #1 // value\n\nret", 0x1000));
    }

    [Fact]
    public void LiteralLoadToLabelEncodesPcRelativeOffset()
    {
        Assert.Equal(new[] { 0x58000040u }, Assembled("ldr x0, 0x1008", 0x1000));
        Assert.Equal(new[] { 0x58000040u, Ret, Nop }, Assembled("ldr x0, here\nret\nhere:\nnop", 0x1000));
    }

    [Fact]
    public void UnknownLabelNamesItsLine()
    {
        var result = Arm64Body.Assemble("nop\nb nowhere", 0x1000);
        Assert.False(result.IsOk);
        Assert.StartsWith("line 2: unknown label nowhere", result.Error);
    }

    [Fact]
    public void DuplicateLabelNamesItsLine()
    {
        var result = Arm64Body.Assemble("a:\nnop\na:\nret", 0x1000);
        Assert.False(result.IsOk);
        Assert.StartsWith("line 3: duplicate label a", result.Error);
    }

    [Fact]
    public void AssemblerErrorNamesItsLine()
    {
        var result = Arm64Body.Assemble("nop\nfrobnicate x0", 0x1000);
        Assert.False(result.IsOk);
        Assert.StartsWith("line 2:", result.Error);
    }

    [Fact]
    public void EmptyTextIsRefused()
    {
        Assert.False(Arm64Body.Assemble("// nothing here\n\n", 0x1000).IsOk);
    }

    [Fact]
    public void ListingLabelsInternalJumpsOnly()
    {
        var code = Bytes(0x14000002, Nop, Ret);
        Assert.Equal("b loc_1008\nnop\nloc_1008:\nret", Arm64Body.Listing(code, 0x1000));
    }

    [Fact]
    public void ListingKeepsExternalJumpsAbsolute()
    {
        var code = Bytes(0x94000010, Ret);
        Assert.Equal("bl #0x1040\nret", Arm64Body.Listing(code, 0x1000));
    }

    [Fact]
    public void ListingRoundTripsToTheSameWords()
    {
        var code = Bytes(0x58000040, 0x14000002, Nop, Ret, 0x12345678);
        Assert.Equal(Words(code), Assembled(Arm64Body.Listing(code, 0x1000), 0x1000));
    }

    [Fact]
    public void InsertedNopAboveTheLabelKeepsJumpOnItsInstruction()
    {
        var code = Bytes(0x14000002, Nop, Ret);
        string listing = "nop\n" + Arm64Body.Listing(code, 0x1000);
        Assert.Equal(new[] { Nop, 0x14000002u, Nop, Ret }, Assembled(listing, 0x1000));
    }

    [Fact]
    public void RegisterJumpIsReported()
    {
        Assert.True(Arm64Body.HasRegisterJump(Bytes(Nop, 0xD61F0200, Ret)));
        Assert.False(Arm64Body.HasRegisterJump(Bytes(Nop, 0x14000002, Ret)));
    }

    [Fact]
    public void LiteralLoadIntoTheLastVectorRegisterKeepsItsLabel()
    {
        byte[] code = [0x5F, 0x00, 0x00, 0x5C, 0xC0, 0x03, 0x5F, 0xD6, 0x00, 0x00, 0x80, 0x3F, 0x00, 0x00, 0x00, 0x00];

        string text = Arm64Body.Listing(code, 0x1000);

        Assert.StartsWith("ldr d31, loc_1008", text);
        Assert.Equal(code, Arm64Body.Assemble(text, 0x1000).Value!);
    }

    [Fact]
    public void RawWordAcceptsAnySpacing()
    {
        Assert.Equal(new[] { 0x12345678u, Ret }, Assembled(".inst\t0x12345678\n.INST   0xD65F03C0 // raw", 0x1000));
    }
}
