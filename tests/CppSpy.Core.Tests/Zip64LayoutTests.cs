using System.Buffers.Binary;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class Zip64LayoutTests
{
    [Fact]
    public void ExtraWritesTheZip64IdSizeAndLittleEndianValues()
    {
        byte[] extra = Zip64Layout.Extra(5, 300);
        Assert.Equal(new byte[] { 0x01, 0x00, 0x10, 0x00 }, extra[..4]);
        Assert.Equal(5UL, BinaryPrimitives.ReadUInt64LittleEndian(extra.AsSpan(4)));
        Assert.Equal(300UL, BinaryPrimitives.ReadUInt64LittleEndian(extra.AsSpan(12)));
    }

    [Fact]
    public void ExtraValuesAreFoundAfterOtherFields()
    {
        byte[] other = [0xAA, 0xBB, 0x02, 0x00, 0x11, 0x22];
        byte[] extra = [.. other, .. Zip64Layout.Extra(7, 9)];
        Assert.True(Zip64Layout.TryExtraValues(extra, 2, out var values));
        Assert.Equal(new long[] { 7, 9 }, values);
    }

    [Fact]
    public void ExtraValuesFailWhenFewerValuesAreStored()
    {
        Assert.False(Zip64Layout.TryExtraValues(Zip64Layout.Extra(7), 2, out _));
    }

    [Fact]
    public void ExtraValuesFailWhenAFieldRunsPastTheEnd()
    {
        Assert.False(Zip64Layout.TryExtraValues([0x01, 0x00, 0xFF, 0x00], 1, out _));
    }

    [Fact]
    public void ExtraValuesAreEmptyWhenNoneAreWanted()
    {
        Assert.True(Zip64Layout.TryExtraValues([], 0, out var values));
        Assert.Empty(values);
    }

    [Fact]
    public void RecordPlacesEntryCountSizeAndOffsetAtTheSpecOffsets()
    {
        byte[] record = Zip64Layout.Record(4, 100, 5000);
        Assert.Equal(Zip64Layout.RecordSize, record.Length);
        Assert.Equal(0x06064B50u, BinaryPrimitives.ReadUInt32LittleEndian(record));
        Assert.Equal(44UL, BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(4)));
        Assert.Equal(45, BinaryPrimitives.ReadUInt16LittleEndian(record.AsSpan(12)));
        Assert.Equal(4UL, BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(24)));
        Assert.Equal(4UL, BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(32)));
        Assert.Equal(100UL, BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(40)));
        Assert.Equal(5000UL, BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(48)));
    }

    [Fact]
    public void LocatorPointsAtTheRecordAndCountsOneDisk()
    {
        byte[] locator = Zip64Layout.Locator(12345);
        Assert.Equal(Zip64Layout.LocatorSize, locator.Length);
        Assert.Equal(0x07064B50u, BinaryPrimitives.ReadUInt32LittleEndian(locator));
        Assert.Equal(12345UL, BinaryPrimitives.ReadUInt64LittleEndian(locator.AsSpan(8)));
        Assert.Equal(1u, BinaryPrimitives.ReadUInt32LittleEndian(locator.AsSpan(16)));
    }
}
