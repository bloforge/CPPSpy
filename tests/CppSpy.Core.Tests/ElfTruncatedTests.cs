using System.Buffers.Binary;

namespace CppSpy.Core.Tests;

public class ElfTruncatedTests
{
    private static byte[] NewElf(int size, ulong phoff, int phnum, ulong shoff, int shnum)
    {
        var raw = new byte[size];
        raw[0] = 0x7F;
        raw[1] = (byte)'E';
        raw[2] = (byte)'L';
        raw[3] = (byte)'F';
        raw[4] = 2;
        raw[5] = 1;
        raw[6] = 1;
        Put(raw, 0x10, 3, 2);
        Put(raw, 0x12, 183, 2);
        Put(raw, 0x14, 1, 4);
        Put(raw, 0x20, phoff, 8);
        Put(raw, 0x28, shoff, 8);
        Put(raw, 0x34, 64, 2);
        Put(raw, 0x36, 56, 2);
        Put(raw, 0x38, (ulong)phnum, 2);
        Put(raw, 0x3A, 64, 2);
        Put(raw, 0x3C, (ulong)shnum, 2);
        return raw;
    }

    private static void Put(byte[] raw, int offset, ulong value, int width = 8)
    {
        for (int i = 0; i < width; i++) raw[offset + i] = (byte)(value >> (8 * i));
    }

    private static void Segment(byte[] raw, int offset, uint type, uint flags, ulong fileSize)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(offset), type);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(offset + 4), flags);
        Put(raw, offset + 8, 0, 8);
        Put(raw, offset + 16, 0, 8);
        Put(raw, offset + 24, 0, 8);
        Put(raw, offset + 32, fileSize, 8);
        Put(raw, offset + 40, fileSize, 8);
        Put(raw, offset + 48, 0x1000, 8);
    }

    private static void Section(byte[] raw, int offset, uint type, ulong flags, ulong addr, ulong fileOffset, ulong size, uint link = 0)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(offset + 4), type);
        Put(raw, offset + 8, flags, 8);
        Put(raw, offset + 16, addr, 8);
        Put(raw, offset + 24, fileOffset, 8);
        Put(raw, offset + 32, size, 8);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(offset + 40), link);
    }

    private static void Symbol(byte[] raw, int offset, uint nameOffset, ulong value, ulong size)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(offset), nameOffset);
        raw[offset + 4] = 0x12;
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(offset + 6), 1);
        Put(raw, offset + 8, value, 8);
        Put(raw, offset + 16, size, 8);
    }

    [Fact]
    public void CutSectionTableKeepsTheEntriesThatFit()
    {
        var raw = NewElf(0x180, phoff: 0x40, phnum: 1, shoff: 0x100, shnum: 4);
        Segment(raw, 0x40, 1, 5, 0x180);
        Section(raw, 0x140, 1, 6, 0x100, 0x100, 0x40);

        var image = ElfLoader.Load(raw, "cut.so").Unwrap();

        Assert.Equal(2, image.Sections.Count);
        Assert.Equal("PROGBITS", image.Sections[1].Type);
        Assert.Equal(0x40ul, image.Sections[1].Size);
        Assert.Contains(image.LoadWarnings, w => w.Contains("kept 2 of 4"));
    }

    [Fact]
    public void CutSymbolTableKeepsTheSymbolsThatFit()
    {
        var raw = NewElf(0x300, phoff: 0x40, phnum: 1, shoff: 0x200, shnum: 3);
        Segment(raw, 0x40, 1, 5, 0x300);
        Section(raw, 0x240, 11, 2, 0x2C0, 0x2C0, 240, link: 2);
        Section(raw, 0x280, 3, 2, 0x2F0, 0x2F0, 5);
        Symbol(raw, 0x2D8, 1, 0x100, 0x10);
        raw[0x2F1] = (byte)'f';
        raw[0x2F2] = (byte)'o';
        raw[0x2F3] = (byte)'o';

        var image = ElfLoader.Load(raw, "cut.so").Unwrap();

        Assert.Equal("foo", Assert.Single(image.Exports).Name);
        Assert.Contains(image.LoadWarnings, w => w.Contains("end of file"));
    }

    [Fact]
    public void CutProgramHeaderTableKeepsTheSegmentsThatFit()
    {
        var raw = NewElf(0x78, phoff: 0x40, phnum: 2, shoff: 0, shnum: 0);
        Segment(raw, 0x40, 1, 5, 0x78);

        var image = ElfLoader.Load(raw, "cut.so").Unwrap();

        Assert.Single(image.Segments);
        Assert.Contains(image.LoadWarnings, w => w.Contains("kept 1 of 2"));
    }
}
