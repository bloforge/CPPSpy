using System.Buffers.Binary;
using CppSpy.Core.Arch;
using CppSpy.Core.Scripting.Metadata;

namespace CppSpy.Core.Tests;

public class MethodPointerTableTests
{
    [Fact]
    public void AddedRowsGetTheirOwnSlotAndKeepTheOldOnes()
    {
        var result = MethodPointerTable.Extend([0x1000UL, 0x2000UL], new Dictionary<int, ulong> { [3] = 0x9000UL });

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(new ulong[] { 0x1000, 0x2000, 0x9000 }, result.Value);
    }

    [Fact]
    public void RowPastTheOldTableGrowsItWithZeroGaps()
    {
        var result = MethodPointerTable.Extend([0x1000UL], new Dictionary<int, ulong> { [4] = 0x9000UL });

        Assert.Equal(new ulong[] { 0x1000, 0, 0, 0x9000 }, result.Value);
    }

    [Fact]
    public void RowThatAlreadyHasCodeIsRefused()
    {
        var result = MethodPointerTable.Extend([0x1000UL], new Dictionary<int, ulong> { [1] = 0x9000UL });

        Assert.False(result.IsOk);
        Assert.Contains("already has code", result.Error);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    public void RowBelowOneIsRefused(int rid)
    {
        Assert.False(MethodPointerTable.Extend([0x1000UL], new Dictionary<int, ulong> { [rid] = 0x9000UL }).IsOk);
    }

    [Fact]
    public void AddedRowWithoutCodeIsRefused() =>
        Assert.False(MethodPointerTable.Extend([0x1000UL], new Dictionary<int, ulong> { [2] = 0 }).IsOk);

    [Fact]
    public void SerializeWritesLittleEndianEightByteSlots()
    {
        var bytes = MethodPointerTable.Serialize([0x0102030405060708UL, 0x10UL]);

        Assert.Equal(16, bytes.Length);
        Assert.Equal(0x0102030405060708UL, BinaryPrimitives.ReadUInt64LittleEndian(bytes));
        Assert.Equal(0x10UL, BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(8)));
    }

    [Fact]
    public void RelocationSlotsCoverOnlyNonZeroEntries() =>
        Assert.Equal(new ulong[] { 0x5000, 0x5010 }, MethodPointerTable.RelocationSlots(0x5000, [0x1UL, 0UL, 0x2UL]));

    [Fact]
    public void VoidInvokerMovesTheObjectIntoTheFirstArgumentAndJumpsToTheMethod()
    {
        var words = InvokerStub.VoidWithoutArguments();

        Assert.Equal(3, words.Length);
        Assert.Equal(0u, (words[0] >> 16) & 31);
        Assert.Equal(9u, words[0] & 31);
        Assert.Equal(2u, (words[1] >> 16) & 31);
        Assert.Equal(0u, words[1] & 31);
        Assert.Equal(9u, (words[2] >> 5) & 31);
        Assert.True(A64.IsBr(words[2]));
    }
}
