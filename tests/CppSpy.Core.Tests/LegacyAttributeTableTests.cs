using System.Buffers.Binary;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class LegacyAttributeTableTests
{
    private static byte[] Build((uint Token, int Start, int Count)[] entries, int[] types, int infoSlot)
    {
        const int infoAt = 300;
        int typesAt = infoAt + entries.Length * 12;
        var data = new byte[typesAt + types.Length * 4];
        WriteInt(data, 8 + infoSlot * 8, infoAt);
        WriteInt(data, 8 + infoSlot * 8 + 4, entries.Length * 12);
        WriteInt(data, 8 + (infoSlot + 1) * 8, typesAt);
        WriteInt(data, 8 + (infoSlot + 1) * 8 + 4, types.Length * 4);
        for (int i = 0; i < entries.Length; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(infoAt + i * 12), entries[i].Token);
            WriteInt(data, infoAt + i * 12 + 4, entries[i].Start);
            WriteInt(data, infoAt + i * 12 + 8, entries[i].Count);
        }
        for (int i = 0; i < types.Length; i++) WriteInt(data, typesAt + i * 4, types[i]);
        return data;
    }

    private static void WriteInt(byte[] data, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(at), value);

    private static ImageDef Image(int start, uint count) => new(0, 0, 0, 0, 0, 0, -1, 0, start, count);

    [Theory]
    [InlineData(27, 24)]
    [InlineData(28, 24)]
    [InlineData(26, 26)]
    [InlineData(25, 26)]
    public void ReadsAttributeTablesFromTheSlotForEachVersion(int version, int infoSlot)
    {
        var data = Build([(0x02000005, 0, 2), (0x06000010, 2, 1)], [11, 22, 33], infoSlot);
        var table = LegacyAttributeTable.Read(data, version, [Image(0, 2)]);

        Assert.Equal([11, 22], table.TypesOf(0, 0x02000005));
        Assert.Equal([33], table.TypesOf(0, 0x06000010));
    }

    [Fact]
    public void ImageSliceOnlyReachesItsOwnEntries()
    {
        var data = Build([(0x02000005, 0, 2), (0x06000010, 2, 1)], [11, 22, 33], 24);
        var table = LegacyAttributeTable.Read(data, 27, [Image(1, 1)]);

        Assert.Empty(table.TypesOf(0, 0x02000005));
        Assert.Equal([33], table.TypesOf(0, 0x06000010));
    }

    [Fact]
    public void UnknownTokenAndImageGiveNoAttributes()
    {
        var data = Build([(0x02000005, 0, 2)], [11, 22], 24);
        var table = LegacyAttributeTable.Read(data, 27, [Image(0, 1)]);

        Assert.Empty(table.TypesOf(0, 0x02000099));
        Assert.Empty(table.TypesOf(-1, 0x02000005));
    }

    [Fact]
    public void RangePastTheTypeTableGivesNoAttributes()
    {
        var data = Build([(0x02000005, 1, 3)], [11, 22], 24);
        var table = LegacyAttributeTable.Read(data, 27, [Image(0, 1)]);

        Assert.Empty(table.TypesOf(0, 0x02000005));
    }

    [Fact]
    public void ImageRangePastTheEntryTableIsIgnored()
    {
        var data = Build([(0x02000005, 0, 1)], [11], 24);
        var table = LegacyAttributeTable.Read(data, 27, [Image(0, 2)]);

        Assert.Empty(table.TypesOf(0, 0x02000005));
    }

    [Fact]
    public void VersionWithModernTablesReadsNothing()
    {
        var data = Build([(0x02000005, 0, 1)], [11], 24);
        var table = LegacyAttributeTable.Read(data, 29, [Image(0, 1)]);

        Assert.Empty(table.TypesOf(0, 0x02000005));
    }
}
