using System.Buffers.Binary;
using CppSpy.Core.Analysis;
using CppSpy.Core.Scripting.Metadata;

namespace CppSpy.Core.Tests;

public class ElfTransactionTests
{
    private const ulong SlotA = 0x300, SlotB = 0x308, NewSlotA = 0x310, NewSlotB = 0x318;
    private static readonly byte[] Code = [0x1F, 0x20, 0x03, 0xD5, 0xC0, 0x03, 0x5F, 0xD6];

    internal static byte[] MakeLibrary(params (long Tag, long Value)[] extraTags)
    {
        const int size = 0x500;
        var raw = new byte[size];
        raw[0] = 0x7F; raw[1] = (byte)'E'; raw[2] = (byte)'L'; raw[3] = (byte)'F';
        raw[4] = 2; raw[5] = 1; raw[6] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(16), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(18), 183);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(32), 0x40);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(40), 0x440);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(52), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(54), 56);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(56), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(58), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(60), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(62), 2);

        WritePhdr(raw, 0x40, 6, 4, 0x40, 3 * 56, 8);
        WritePhdr(raw, 0x40 + 56, 1, 7, 0, size, 0x1000);
        WritePhdr(raw, 0x40 + 112, 2, 6, 0x100, 0x80, 8);

        var tags = new List<(long, long)> { (7, 0x200), (8, 48) };
        tags.AddRange(extraTags);
        if (!extraTags.Any(t => t.Tag == 9)) tags.Add((9, 24));
        tags.Add((0, 0));
        for (int i = 0; i < tags.Count; i++)
        {
            BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(0x100 + i * 16), tags[i].Item1);
            BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(0x108 + i * 16), tags[i].Item2);
        }

        WriteRela(raw, 0x200, SlotA, 0x1234);
        WriteRela(raw, 0x218, SlotB, 0x5678);

        var names = "\0.rela.dyn\0.shstrtab\0"u8.ToArray();
        names.CopyTo(raw, 0x400);
        WriteSection(raw, 0x440 + 64, 1, 4, 0x200, 0x200, 48, 0, 0, 24);
        WriteSection(raw, 0x440 + 128, 11, 3, 0, 0x400, (ulong)names.Length, 0, 0, 1);
        return raw;
    }

    [Fact]
    public void CommitAddsRelativeEntriesAndMovesTheTableToAWritableSegment()
    {
        var transaction = new ElfTransaction(MakeLibrary());
        transaction.Pointer(NewSlotA, 0x4000);
        transaction.Pointer(NewSlotB, 0x4010);
        var output = transaction.Commit();

        Assert.True(output.IsOk, output.Error);
        var loaded = ElfLoader.Load(output.Value!, "lib.so");
        Assert.True(loaded.IsOk, loaded.Error);
        Assert.True(loaded.Value!.Relocations.TryGet(SlotA, out ulong keptA));
        Assert.Equal(0x1234UL, keptA);
        Assert.True(loaded.Value!.Relocations.TryGet(SlotB, out ulong keptB));
        Assert.Equal(0x5678UL, keptB);
        Assert.True(loaded.Value!.Relocations.TryGet(NewSlotA, out ulong newA));
        Assert.Equal(0x4000UL, newA);
        Assert.True(loaded.Value!.Relocations.TryGet(NewSlotB, out ulong newB));
        Assert.Equal(0x4010UL, newB);
    }

    [Fact]
    public void PointerToASlotWithARelocationReplacesItsAddend()
    {
        var transaction = new ElfTransaction(MakeLibrary());
        transaction.Pointer(SlotA, 0x4444);
        transaction.Pointer(SlotA, 0x5555);
        var output = transaction.Commit();

        Assert.True(output.IsOk, output.Error);
        Assert.Equal(48UL, ReadDynamic(output.Value!, 8));
        var loaded = ElfLoader.Load(output.Value!, "lib.so").Value!;
        Assert.True(loaded.Relocations.TryGet(SlotA, out ulong value));
        Assert.Equal(0x5555UL, value);
        Assert.Equal(0x5555UL, BinaryPrimitives.ReadUInt64LittleEndian(output.Value!.AsSpan((int)SlotA)));
    }

    [Fact]
    public void CommitPointsTheDynamicTableAndSectionAtTheNewRelocations()
    {
        var transaction = new ElfTransaction(MakeLibrary());
        transaction.Pointer(NewSlotA, 0x4000);
        var bytes = transaction.Commit().Value!;

        var headers = ElfProgramHeader.Read(bytes).Value!;
        var writable = headers.Last(h => h.Type == ElfProgramHeader.TypeLoad);
        Assert.Equal(ElfProgramHeader.FlagRead | ElfProgramHeader.FlagWrite, writable.Flags);
        ulong relaAddress = ReadDynamic(bytes, 7), relaSize = ReadDynamic(bytes, 8);
        Assert.Equal(48UL + 24, relaSize);
        Assert.InRange(relaAddress, writable.VAddr, writable.VAddr + writable.MemSize - 1);
        Assert.Equal(relaAddress, BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(0x440 + 64 + 16)));
        Assert.Equal(relaSize, BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(0x440 + 64 + 32)));
    }

    [Fact]
    public void CommitWritesThePointerValueIntoTheSlot()
    {
        var transaction = new ElfTransaction(MakeLibrary());
        transaction.Pointer(NewSlotA, 0xABCDEF01);
        var bytes = transaction.Commit().Value!;

        Assert.Equal(0xABCDEF01UL, BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan((int)NewSlotA)));
    }

    [Fact]
    public void AddedCodeGetsAnExecutableSegment()
    {
        var transaction = new ElfTransaction(MakeLibrary());
        var address = transaction.AddCode(Code).Value;
        var bytes = transaction.Commit().Value!;

        var headers = ElfProgramHeader.Read(bytes).Value!;
        var code = headers.Single(h => h.Type == ElfProgramHeader.TypeLoad && h.Flags == (ElfProgramHeader.FlagRead | ElfProgramHeader.FlagExecute));
        Assert.Equal(address, code.VAddr);
        Assert.Equal(0UL, code.Offset % ElfTransaction.SegmentAlign);
        Assert.Equal(Code, bytes.AsSpan((int)code.Offset, Code.Length).ToArray());
    }

    [Fact]
    public void ReservedCodeIsZeroFilledAndWritableAtItsAddress()
    {
        var transaction = new ElfTransaction(MakeLibrary());
        var reserved = transaction.ReserveCode(0x1000).Value;
        transaction.Write(reserved + 0x10, [0xC0, 0x03, 0x5F, 0xD6]);
        var bytes = transaction.Commit().Value!;

        var code = ElfProgramHeader.Read(bytes).Value!.Single(h => h.Type == ElfProgramHeader.TypeLoad && h.Flags == (ElfProgramHeader.FlagRead | ElfProgramHeader.FlagExecute));
        Assert.Equal(transaction.CodeBase, code.VAddr);
        Assert.Equal(reserved, code.VAddr);
        Assert.Equal(new byte[] { 0xC0, 0x03, 0x5F, 0xD6 }, bytes.AsSpan((int)(code.Offset + 0x10), 4).ToArray());
        Assert.Equal(0, bytes[(int)code.Offset]);
    }

    [Fact]
    public void AddDataReturnsAlignedAddressesInsideTheWritableSegment()
    {
        var transaction = new ElfTransaction(MakeLibrary());
        var first = transaction.AddData(12, 16).Value;
        var second = transaction.AddData(8, 8).Value;

        Assert.Equal(0UL, first % 16);
        Assert.True(second >= first + 12);
        Assert.Equal(0UL, second % 8);
    }

    [Fact]
    public void AddDataRefusesBadAlignment()
    {
        Assert.False(new ElfTransaction(MakeLibrary()).AddData(8, 3).IsOk);
    }

    [Fact]
    public void AddCodeRefusesCodeThatDoesNotFit()
    {
        var transaction = new ElfTransaction(MakeLibrary(), 0x1000);
        Assert.False(transaction.AddCode(new byte[0x2000]).IsOk);
    }

    [Fact]
    public void WriteOutsideTheFileFails()
    {
        var transaction = new ElfTransaction(MakeLibrary());
        transaction.Write(0x90000, [1, 2, 3, 4]);
        Assert.False(transaction.Commit().IsOk);
    }

    [Fact]
    public void RelrLibraryGetsThePointerInItsPlainRelaCopy()
    {
        var transaction = new ElfTransaction(MakeLibrary((36, 0x600), (35, 16)));
        transaction.Pointer(NewSlotA, 0x4000);
        var output = transaction.Commit();

        Assert.True(output.IsOk, output.Error);
        var loaded = ElfLoader.Load(output.Value!, "lib.so");
        Assert.True(loaded.Value!.Relocations.TryGet(NewSlotA, out ulong target));
        Assert.Equal(0x4000UL, target);
        Assert.True(loaded.Value!.Relocations.TryGet(SlotA, out ulong kept));
        Assert.Equal(0x1234UL, kept);
    }

    [Fact]
    public void AndroidPackedLibraryGetsThePointerInItsPlainRelaCopy()
    {
        var transaction = new ElfTransaction(MakeLibrary((0x60000012, 24)));
        transaction.Pointer(NewSlotA, 0x4000);
        var output = transaction.Commit();

        Assert.True(output.IsOk, output.Error);
        var loaded = ElfLoader.Load(output.Value!, "lib.so");
        Assert.True(loaded.Value!.Relocations.TryGet(NewSlotA, out ulong target));
        Assert.Equal(0x4000UL, target);
    }

    [Fact]
    public void RelocationEntriesOfAnotherSizeAreRefused()
    {
        var result = WithPointer(MakeLibrary((9, 16))).Commit();
        Assert.False(result.IsOk);
    }

    [Fact]
    public void RelrLibraryWithoutPointersStillCommits()
    {
        var transaction = new ElfTransaction(MakeLibrary((36, 0x600), (35, 16)));
        var code = transaction.AddCode([0x1F, 0x20, 0x03, 0xD5]);

        Assert.True(code.IsOk);
        Assert.True(transaction.Commit().IsOk);
    }

    private static ElfTransaction WithPointer(byte[] library)
    {
        var transaction = new ElfTransaction(library);
        var slot = transaction.AddData(8);
        Assert.True(slot.IsOk);
        transaction.Pointer(slot.Value, 0x1000);
        return transaction;
    }

    [Fact]
    public void NotAnElfFileIsRefused()
    {
        var result = new ElfTransaction(new byte[200]).Commit();
        Assert.False(result.IsOk);
        Assert.Contains("not an elf", result.Error);
    }

    private static void WritePhdr(byte[] raw, int at, uint type, uint flags, ulong offset, ulong size, ulong align)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(at), type);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(at + 4), flags);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 8), offset);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 16), offset);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 24), offset);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 32), size);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 40), size);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 48), align);
    }

    private static void WriteRela(byte[] raw, int at, ulong slot, ulong addend)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at), slot);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 8), ElfTransaction.RelativeType);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 16), addend);
    }

    private static void WriteSection(byte[] raw, int at, uint name, uint type, ulong addr, ulong offset, ulong size, uint link, uint info, ulong entrySize)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(at), name);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(at + 4), type);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 16), addr);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 24), offset);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 32), size);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(at + 40), link);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(at + 44), info);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 56), entrySize);
    }

    private static ulong ReadDynamic(byte[] bytes, long tag)
    {
        var headers = ElfProgramHeader.Read(bytes).Value!;
        var dynamic = headers.Single(h => h.Type == ElfProgramHeader.TypeDynamic);
        for (ulong at = dynamic.Offset; ; at += 16)
        {
            long found = BinaryPrimitives.ReadInt64LittleEndian(bytes.AsSpan((int)at));
            if (found == tag) return BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan((int)at + 8));
            if (found == 0) return 0;
        }
    }
}
