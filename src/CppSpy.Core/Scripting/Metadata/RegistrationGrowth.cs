using System.Buffers.Binary;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Metadata;

public static class RegistrationGrowth
{
    private const int PointerSize = 8, TypeSize = 16, TypeDefinitionSizesSize = 16;

    public static Result<int> AddTypes(ElfTransaction transaction, BinaryImage image, Il2CppRegistration registration, bool tablesInMetadata, IReadOnlyList<ScriptTypeRegistration> types)
    {
        if (types.Count == 0) return Result<int>.Fail("no types to register");
        if (registration.MetadataRegistration == 0) return Result<int>.Fail("metadata registration is unknown");
        var reader = new PtrReader(image);
        var (typesAt, fieldOffsetsAt, typeSizesAt) = tablesInMetadata ? (32UL, 48UL, 64UL) : (48UL, 80UL, 96UL);
        ulong meta = registration.MetadataRegistration;

        long typeDefCount = registration.FieldOffsetsCount;
        if (typeDefCount <= 0 || registration.TypesCount < typeDefCount) return Result<int>.Fail("registration type counts are inconsistent");
        long sizesCount = (long)reader.U64(meta + typeSizesAt);
        if (sizesCount != typeDefCount || (long)reader.U64(meta + fieldOffsetsAt) != typeDefCount)
            return Result<int>.Fail("type size table does not match the type definitions");
        for (int i = 0; i < types.Count; i++)
            if (types[i].TypeDefIndex != typeDefCount + i) return Result<int>.Fail("new types must follow the existing type definitions");

        var oldTypes = ReadPointers(reader, registration.Types, registration.TypesCount);
        var oldFieldOffsets = ReadPointers(reader, registration.FieldOffsets, registration.FieldOffsetsCount);
        var oldSizes = ReadPointers(reader, reader.Ptr(meta + typeSizesAt + 8), sizesCount);
        if (!oldTypes.IsOk) return Result<int>.Fail(oldTypes.Error!);
        if (!oldFieldOffsets.IsOk) return Result<int>.Fail(oldFieldOffsets.Error!);
        if (!oldSizes.IsOk) return Result<int>.Fail(oldSizes.Error!);

        var typeAddresses = new List<ulong>();
        var offsetAddresses = new List<ulong>();
        var sizeAddresses = new List<ulong>();
        foreach (var type in types)
        {
            var typeAddress = Reserve(transaction, TypeSize);
            if (!typeAddress.IsOk) return Result<int>.Fail(typeAddress.Error!);
            transaction.Write(typeAddress.Value, TypeBytes(type));
            typeAddresses.Add(typeAddress.Value);

            var offsets = Reserve(transaction, Math.Max(1, type.FieldOffsets.Count) * 4);
            if (!offsets.IsOk) return Result<int>.Fail(offsets.Error!);
            var offsetBytes = new byte[Math.Max(1, type.FieldOffsets.Count) * 4];
            for (int f = 0; f < type.FieldOffsets.Count; f++) BinaryPrimitives.WriteInt32LittleEndian(offsetBytes.AsSpan(f * 4), type.FieldOffsets[f]);
            transaction.Write(offsets.Value, offsetBytes);
            offsetAddresses.Add(offsets.Value);

            var size = Reserve(transaction, TypeDefinitionSizesSize);
            if (!size.IsOk) return Result<int>.Fail(size.Error!);
            transaction.Write(size.Value, DefinitionSizesBytes(type));
            sizeAddresses.Add(size.Value);
        }

        int typeBase = (int)registration.TypesCount;
        var typesArray = Grow(transaction, oldTypes.Value!, typeAddresses);
        if (!typesArray.IsOk) return Result<int>.Fail(typesArray.Error!);
        var offsetsArray = Grow(transaction, oldFieldOffsets.Value!, offsetAddresses);
        if (!offsetsArray.IsOk) return Result<int>.Fail(offsetsArray.Error!);
        var sizesArray = Grow(transaction, oldSizes.Value!, sizeAddresses);
        if (!sizesArray.IsOk) return Result<int>.Fail(sizesArray.Error!);

        transaction.Write(meta + typesAt, CountBytes(typeBase + types.Count));
        transaction.Pointer(meta + typesAt + PointerSize, typesArray.Value);
        transaction.Write(meta + fieldOffsetsAt, CountBytes((int)typeDefCount + types.Count));
        transaction.Pointer(meta + fieldOffsetsAt + PointerSize, offsetsArray.Value);
        transaction.Write(meta + typeSizesAt, CountBytes((int)typeDefCount + types.Count));
        transaction.Pointer(meta + typeSizesAt + PointerSize, sizesArray.Value);
        return Result<int>.Ok(typeBase);
    }

    private static Result<ulong> Reserve(ElfTransaction transaction, int size) => transaction.AddData(size, 8);

    private static Result<ulong> Grow(ElfTransaction transaction, IReadOnlyList<ulong> old, IReadOnlyList<ulong> added)
    {
        var array = transaction.AddData((old.Count + added.Count) * PointerSize, 8);
        if (!array.IsOk) return array;
        for (int i = 0; i < old.Count; i++)
            if (old[i] != 0) transaction.Pointer(array.Value + (ulong)i * PointerSize, old[i]);
        for (int i = 0; i < added.Count; i++)
            transaction.Pointer(array.Value + (ulong)(old.Count + i) * PointerSize, added[i]);
        return array;
    }

    private static Result<ulong[]> ReadPointers(PtrReader reader, ulong array, long count)
    {
        if (count < 0 || count > 5_000_000) return Result<ulong[]>.Fail("registration table count is out of range");
        var pointers = new ulong[count];
        for (long i = 0; i < count; i++)
        {
            ulong slot = array + (ulong)i * PointerSize;
            if (!reader.IsMapped(slot, PointerSize)) return Result<ulong[]>.Fail("registration table lies outside the file");
            pointers[i] = reader.Ptr(slot);
        }
        return Result<ulong[]>.Ok(pointers);
    }

    private static byte[] TypeBytes(ScriptTypeRegistration type)
    {
        var bytes = new byte[TypeSize];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, (ulong)(uint)type.TypeDefIndex);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), type.Attributes | (uint)(type.IsValueType ? Et.ValueType : Et.Class) << 16);
        return bytes;
    }

    private static byte[] DefinitionSizesBytes(ScriptTypeRegistration type)
    {
        var bytes = new byte[TypeDefinitionSizesSize];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, type.InstanceSize);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), type.NativeSize);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8), type.StaticFieldsSize);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(12), type.ThreadStaticFieldsSize);
        return bytes;
    }

    private static byte[] CountBytes(int count)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, count);
        return bytes;
    }
}
