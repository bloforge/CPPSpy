using System.Buffers.Binary;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class RegistrationTableTests
{
    private const ulong Data = 0x1000;
    private const ulong Bss = 0x2000;
    private const ulong Code = 0x4000;

    [Fact]
    public void TableStoredInTheFileIsAccepted() =>
        Assert.True(RegistrationFinder.HoldsTable(Reader(), Data + 8, 16));

    [Fact]
    public void ZeroFilledTableIsAccepted() =>
        Assert.True(RegistrationFinder.HoldsTable(Reader(), Bss + 0x10, 8));

    [Fact]
    public void TableThatRunsPastTheZeroFilledSectionIsRefused() =>
        Assert.False(RegistrationFinder.HoldsTable(Reader(), Bss + 0xF8, 16));

    [Fact]
    public void TableOutsideEverySectionIsRefused() =>
        Assert.False(RegistrationFinder.HoldsTable(Reader(), 0x5000, 8));

    [Fact]
    public void GenericEntryThatUsesTheEmptyFirstPointerIsAccepted() =>
        Assert.True(GenericTable(firstPointer: 0));

    [Fact]
    public void GenericPointerOutsideCodeIsRefused() =>
        Assert.False(GenericTable(firstPointer: Data));

    [Fact]
    public void MetadataGenericEntriesAcceptEmptyAndCodePointers()
    {
        var reader = Reader(PointerTable(0, Code));
        Assert.True(RegistrationFinder.ValidGenericMethodEntries(reader, [new GenericMethodEntry(0, 0, -1), new GenericMethodEntry(1, 1, 0)], Data, Data + 8));
    }

    [Fact]
    public void MetadataGenericEntryPointingOutsideCodeIsRefused()
    {
        var reader = Reader(PointerTable(Data, Code));
        Assert.False(RegistrationFinder.ValidGenericMethodEntries(reader, [new GenericMethodEntry(0, 0, -1)], Data, Data + 8));
    }

    [Theory]
    [InlineData(31, 2u, 2u)]
    [InlineData(31, 5u, 5u)]
    [InlineData(108, 1u, 1u)]
    [InlineData(108, 2u, 3u)]
    [InlineData(108, 4u, 5u)]
    [InlineData(108, 5u, 6u)]
    public void Version108UsageKindsSkipTheRemovedTypeKind(int version, uint encoded, uint kind) =>
        Assert.Equal(kind, Il2CppProgram.UsageKindCode(((ulong)encoded << 29) | 1, version));

    private static byte[] PointerTable(params ulong[] pointers)
    {
        var raw = new byte[0x40];
        for (int i = 0; i < pointers.Length; i++) BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(i * 8), pointers[i]);
        return raw;
    }

    private static bool GenericTable(ulong firstPointer)
    {
        var raw = new byte[0x80];
        var span = raw.AsSpan();
        BinaryPrimitives.WriteInt32LittleEndian(span[0x00..], 0);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x04..], 0);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x08..], -1);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x0C..], -1);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x10..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x14..], 1);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x18..], 0);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x1C..], -1);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x20..], 3);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x2C..], 4);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0x40..], firstPointer);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0x48..], Code);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0x50..], Code);
        var reader = Reader(raw);
        return RegistrationFinder.ValidGenericMethodTable(reader, Data, 2, Data + 0x20, 2, Data + 0x40, 2, Data + 0x50, 1, 16, 10);
    }

    private static PtrReader Reader() => Reader(new byte[0x40]);

    private static PtrReader Reader(byte[] raw)
    {
        return new PtrReader(new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = new[]
            {
                new Section(".data", Data, 0, (ulong)raw.Length, "PROGBITS", "WA"),
                new Section(".bss", Bss, (ulong)raw.Length, 0x100, "NOBITS", "WA"),
                new Section(".text", Code, 0, 0x100, "PROGBITS", "AX"),
            },
            Segments = new[] { new Segment("LOAD", Data, 0, (ulong)raw.Length, 0x1100, "RW") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Functions = new List<Function>(),
        });
    }
}
