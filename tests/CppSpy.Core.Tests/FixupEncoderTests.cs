using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class FixupEncoderTests
{
    [Fact]
    public void ForwardCallEncodesItsWordOffset() =>
        Assert.Equal(0x94000040u, FixupEncoder.Encode(0x94000000, FixupKind.Call, 0x1000, 0x1100).Value);

    [Fact]
    public void BackwardCallEncodesANegativeOffset() =>
        Assert.Equal(0x97FFFFC0u, FixupEncoder.Encode(0x94000000, FixupKind.Call, 0x1100, 0x1000).Value);

    [Fact]
    public void CallOriginalUsesTheSameBranchEncoding() =>
        Assert.Equal(0x94000040u, FixupEncoder.Encode(0x94000000, FixupKind.CallOriginal, 0x1000, 0x1100).Value);

    [Fact]
    public void CallOutsideBranchRangeIsRefused()
    {
        var result = FixupEncoder.Encode(0x94000000, FixupKind.Call, 0x1000, 0x1000 + (1UL << 28));
        Assert.False(result.IsOk);
        Assert.Equal("call target is out of branch range", result.Error);
    }

    [Fact]
    public void CallFixupOnANonBranchIsRefused() =>
        Assert.Equal("call fixup is not on a bl", FixupEncoder.Encode(0x14000000, FixupKind.Call, 0x1000, 0x1100).Error);

    [Theory]
    [InlineData(0x1000UL, 0x3000UL, 0xD0000000u)]
    [InlineData(0x1000UL, 0x2000UL, 0xB0000000u)]
    [InlineData(0x1000UL, 0x5000UL, 0x90000020u)]
    [InlineData(0x5000UL, 0x1234UL, 0x90FFFFE0u)]
    public void AdrpEncodesThePageDistance(ulong site, ulong target, uint expected) =>
        Assert.Equal(expected, FixupEncoder.Encode(0x90000000, FixupKind.PageAddress, site, target).Value);

    [Fact]
    public void AdrpKeepsItsRegister()
    {
        uint encoded = FixupEncoder.Encode(0x90000005, FixupKind.PageAddress, 0x1000, 0x3000).Value;
        Assert.Equal(5u, encoded & 0x1F);
    }

    [Fact]
    public void AddPageOffsetEncodesTheLowTwelveBits() =>
        Assert.Equal(0x91048C00u, FixupEncoder.Encode(0x91000000, FixupKind.PageOffset, 0, 0x12345123).Value);

    [Fact]
    public void LoadSlotEncodesTheEightByteScaledOffset() =>
        Assert.Equal(0xF9400C00u, FixupEncoder.Encode(0xF9400000, FixupKind.LoadPageOffset, 0, 0x12345018).Value);

    [Fact]
    public void LoadSlotRefusesAMisalignedAddress() =>
        Assert.Equal("slot address is not 8-byte aligned", FixupEncoder.Encode(0xF9400000, FixupKind.LoadPageOffset, 0, 0x12345004).Error);

    [Fact]
    public void PageFixupsRefuseTheWrongInstruction()
    {
        Assert.False(FixupEncoder.Encode(0x14000000, FixupKind.PageAddress, 0, 0).IsOk);
        Assert.False(FixupEncoder.Encode(0x14000000, FixupKind.PageOffset, 0, 0).IsOk);
        Assert.False(FixupEncoder.Encode(0x14000000, FixupKind.LoadPageOffset, 0, 0).IsOk);
    }
}
