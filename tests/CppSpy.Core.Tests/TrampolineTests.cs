using System.Buffers.Binary;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class TrampolineTests
{
    private const uint Nop = 0xD503201F;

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

    [Fact]
    public void CopiesPlainInstructionsAndJumpsBack()
    {
        var result = HookCave.Relocate(Bytes(Nop, Nop, Nop, Nop), 0x10000, 0x900000);
        Assert.True(result.IsOk, result.Error);
        Assert.Equal(new uint[] { Nop, Nop, Nop, Nop, 0x58000051, 0xD61F0220, 0x10010, 0 }, Words(result.Value!));
    }

    [Fact]
    public void RewritesConditionalBranchAsInvertedSkip()
    {
        var result = HookCave.Relocate(Bytes(0x54000100, Nop, Nop, Nop), 0x10000, 0x900000);
        Assert.True(result.IsOk, result.Error);
        var words = Words(result.Value!);
        Assert.Equal(0x540000A1u, words[0]);
        Assert.Equal(new uint[] { 0x58000051, 0xD61F0220, 0x10020, 0 }, words[1..5]);
    }

    [Theory]
    [InlineData(0x18000020u, 0xB9400220u)]
    [InlineData(0x58000022u, 0xF9400222u)]
    [InlineData(0x98000023u, 0xB9800223u)]
    [InlineData(0x1C000021u, 0xBD400221u)]
    [InlineData(0x5C000021u, 0xFD400221u)]
    [InlineData(0x9C000022u, 0x3DC00222u)]
    [InlineData(0xD8000020u, 0xF9800220u)]
    public void LiteralLoadBecomesLoadThroughX17(uint literalLoad, uint registerLoad)
    {
        var result = HookCave.Relocate(Bytes(literalLoad, Nop, Nop, Nop), 0x10000, 0x900000);
        Assert.True(result.IsOk, result.Error);
        Assert.Equal(new uint[] { 0x58000051, 0x14000003, 0x10004, 0, registerLoad, Nop, Nop, Nop, 0x58000051, 0xD61F0220, 0x10010, 0 }, Words(result.Value!));
    }

    [Fact]
    public void LiteralLoadTargetIsRelativeToItsOwnPosition()
    {
        var result = HookCave.Relocate(Bytes(Nop, 0x98000043, Nop, Nop), 0x10000, 0x900000);
        Assert.True(result.IsOk, result.Error);
        Assert.Equal(new uint[] { Nop, 0x58000051, 0x14000003, 0x1000C, 0, 0xB9800223, Nop, Nop, 0x58000051, 0xD61F0220, 0x10010, 0 }, Words(result.Value!));
    }

    [Fact]
    public void LiteralLoadWithNegativeOffsetKeepsItsTarget()
    {
        var result = HookCave.Relocate(Bytes(0x5CFFFFC1, Nop, Nop, Nop), 0x10000, 0x900000);
        Assert.True(result.IsOk, result.Error);
        Assert.Equal(new uint[] { 0x58000051, 0x14000003, 0xFFF8, 0, 0xFD400221, Nop, Nop, Nop, 0x58000051, 0xD61F0220, 0x10010, 0 }, Words(result.Value!));
    }

    [Fact]
    public void RefusesWrongSize() => Assert.False(HookCave.Relocate(Bytes(Nop), 0x10000, 0x900000).IsOk);
}
