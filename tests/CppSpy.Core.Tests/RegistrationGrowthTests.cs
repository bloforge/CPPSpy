using System.Buffers.Binary;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Metadata;

namespace CppSpy.Core.Tests;

public class RegistrationGrowthTests
{
    private const ulong Meta = 0x800, TypesArray = 0x900, OffsetsArray = 0x940, SizesArray = 0x980;
    private const ulong OldType0 = 0xA00, OldType1 = 0xA10, OldOffsets0 = 0xA20, OldOffsets1 = 0xA30, OldSizes0 = 0xA40, OldSizes1 = 0xA50;

    private static byte[] MakeLibrary()
    {
        const int size = 0x1000;
        var raw = new byte[size];
        raw[0] = 0x7F; raw[1] = (byte)'E'; raw[2] = (byte)'L'; raw[3] = (byte)'F';
        raw[4] = 2; raw[5] = 1; raw[6] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(16), 3);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(18), 183);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(32), 0x40);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(52), 64);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(54), 56);
        BinaryPrimitives.WriteUInt16LittleEndian(raw.AsSpan(56), 2);
        WritePhdr(raw, 0x40, 1, 7, 0, size, 0x1000);
        WritePhdr(raw, 0x40 + 56, 2, 6, 0x100, 0x40, 8);

        long[] dynamic = [7, 0x200, 8, 24 * 9, 9, 24, 0, 0];
        for (int i = 0; i < dynamic.Length; i += 2)
        {
            BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(0x100 + i * 8), dynamic[i]);
            BinaryPrimitives.WriteInt64LittleEndian(raw.AsSpan(0x108 + i * 8), dynamic[i + 1]);
        }

        ulong[] pointerSlots = [Meta + 56, Meta + 88, Meta + 104, TypesArray, TypesArray + 8, OffsetsArray, OffsetsArray + 8, SizesArray, SizesArray + 8];
        ulong[] pointerValues = [TypesArray, OffsetsArray, SizesArray, OldType0, OldType1, OldOffsets0, OldOffsets1, OldSizes0, OldSizes1];
        for (int i = 0; i < pointerSlots.Length; i++)
        {
            int at = 0x200 + i * 24;
            BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at), pointerSlots[i]);
            BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 8), ElfTransaction.RelativeType);
            BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(at + 16), pointerValues[i]);
        }

        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan((int)Meta + 48), 2);
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan((int)Meta + 80), 2);
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan((int)Meta + 96), 2);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan((int)OldType0 + 8), 0x120000);
        BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan((int)OldType1 + 8), 0x120000);
        return raw;
    }

    private static Il2CppRegistration Registration() => new()
    {
        MetadataRegistration = Meta,
        CodeRegistration = 0,
        TypesCount = 2,
        Types = TypesArray,
        FieldOffsetsCount = 2,
        FieldOffsets = OffsetsArray,
        Modules = [],
    };

    private static byte[] Grow(params ScriptTypeRegistration[] types)
    {
        var raw = MakeLibrary();
        var image = ElfLoader.Load(raw, "lib.so").Value!;
        var transaction = new ElfTransaction(raw);
        var result = RegistrationGrowth.AddTypes(transaction, image, Registration(), false, types);
        Assert.True(result.IsOk, result.Error);
        return transaction.Commit().Value!;
    }

    [Fact]
    public void NewTypeIsAppendedAndReadsBack()
    {
        var bytes = Grow(new ScriptTypeRegistration(2, false, 0x7, [0, 16], 32, 4, 8, 12));
        var reader = new PtrReader(ElfLoader.Load(bytes, "lib.so").Value!);

        Assert.Equal(3UL, reader.U32(Meta + 48));
        Assert.Equal(3UL, reader.U32(Meta + 80));
        Assert.Equal(3UL, reader.U32(Meta + 96));
        ulong types = reader.Ptr(Meta + 56), offsets = reader.Ptr(Meta + 88), sizes = reader.Ptr(Meta + 104);
        Assert.Equal(OldType0, reader.Ptr(types));
        Assert.Equal(OldType1, reader.Ptr(types + 8));
        Assert.Equal(OldSizes1, reader.Ptr(sizes + 8));

        ulong newType = reader.Ptr(types + 16);
        Assert.Equal(2UL, reader.U64(newType));
        Assert.Equal(0x120007UL, reader.U32(newType + 8));
        ulong newOffsets = reader.Ptr(offsets + 16);
        Assert.Equal(0, reader.I32(newOffsets));
        Assert.Equal(16, reader.I32(newOffsets + 4));
        ulong newSizes = reader.Ptr(sizes + 16);
        Assert.Equal(32UL, reader.U32(newSizes));
        Assert.Equal(4UL, reader.U32(newSizes + 4));
        Assert.Equal(8UL, reader.U32(newSizes + 8));
        Assert.Equal(12UL, reader.U32(newSizes + 12));
    }

    [Fact]
    public void ValueTypeUsesTheValueTypeCode()
    {
        var bytes = Grow(new ScriptTypeRegistration(2, true, 0, [], 16));
        var reader = new PtrReader(ElfLoader.Load(bytes, "lib.so").Value!);

        ulong newType = reader.Ptr(reader.Ptr(Meta + 56) + 16);
        Assert.Equal(0x11UL, (reader.U32(newType + 8) >> 16) & 0xFF);
    }

    [Fact]
    public void EmptyFieldListGetsOneZeroedOffset()
    {
        var bytes = Grow(new ScriptTypeRegistration(2, false, 0, [], 16));
        var reader = new PtrReader(ElfLoader.Load(bytes, "lib.so").Value!);

        ulong newOffsets = reader.Ptr(reader.Ptr(Meta + 88) + 16);
        Assert.True(reader.IsMapped(newOffsets, 4));
    }

    [Fact]
    public void TypeIndexMustFollowTheExistingDefinitions()
    {
        var raw = MakeLibrary();
        var image = ElfLoader.Load(raw, "lib.so").Value!;
        var result = RegistrationGrowth.AddTypes(new ElfTransaction(raw), image, Registration(), false, [new ScriptTypeRegistration(5, false, 0, [], 16)]);

        Assert.False(result.IsOk);
        Assert.Contains("follow the existing", result.Error);
    }

    [Fact]
    public void StaticFieldGetsItsOwnTypeWithTheStaticAttribute()
    {
        var raw = MakeLibrary();
        var image = ElfLoader.Load(raw, "lib.so").Value!;
        var transaction = new ElfTransaction(raw);
        var result = RegistrationGrowth.AddTypes(transaction, image, Registration(), false, [new ScriptTypeRegistration(2, false, 0, [0], 16, StaticFieldsSize: 8)], [1]);
        Assert.True(result.IsOk, result.Error);
        var reader = new PtrReader(ElfLoader.Load(transaction.Commit().Value!, "lib.so").Value!);

        Assert.Equal(4UL, reader.U32(Meta + 48));
        ulong staticType = reader.Ptr(reader.Ptr(Meta + 56) + 24);
        Assert.Equal(0x120016UL, reader.U32(staticType + 8));
        Assert.Equal(8UL, reader.U32(reader.Ptr(reader.Ptr(Meta + 104) + 16) + 8));
    }

    [Fact]
    public void StaticFieldTypeOutsideTheTableIsRefused()
    {
        var raw = MakeLibrary();
        var image = ElfLoader.Load(raw, "lib.so").Value!;
        var result = RegistrationGrowth.AddTypes(new ElfTransaction(raw), image, Registration(), false, [new ScriptTypeRegistration(2, false, 0, [], 16)], [9]);

        Assert.False(result.IsOk);
        Assert.Equal("static field type is outside the type table", result.Error);
    }

    [Fact]
    public void NoTypesIsRefused()
    {
        var raw = MakeLibrary();
        var image = ElfLoader.Load(raw, "lib.so").Value!;
        Assert.False(RegistrationGrowth.AddTypes(new ElfTransaction(raw), image, Registration(), false, []).IsOk);
    }

    [Fact]
    public void MismatchedTypeSizeTableIsRefused()
    {
        var raw = MakeLibrary();
        BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan((int)Meta + 96), 3);
        var image = ElfLoader.Load(raw, "lib.so").Value!;
        var result = RegistrationGrowth.AddTypes(new ElfTransaction(raw), image, Registration(), false, [new ScriptTypeRegistration(2, false, 0, [], 16)]);

        Assert.False(result.IsOk);
        Assert.Contains("does not match", result.Error);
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
}
