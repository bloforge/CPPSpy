using System.Buffers.Binary;

namespace CppSpy.Core.Scripting.Metadata;

internal readonly record struct ElfProgramHeader(uint Type, uint Flags, ulong Offset, ulong VAddr, ulong PAddr, ulong FileSize, ulong MemSize, ulong Align)
{
    public const int Size = 56;
    public const uint TypeLoad = 1, TypeDynamic = 2, TypePhdr = 6;
    public const uint FlagExecute = 1, FlagWrite = 2, FlagRead = 4;

    public static Result<List<ElfProgramHeader>> Read(byte[] raw)
    {
        if (raw.Length < 64 || raw[0] != 0x7F || raw[1] != 'E' || raw[2] != 'L' || raw[3] != 'F')
            return Result<List<ElfProgramHeader>>.Fail("not an elf file");
        if (raw[4] != 2 || raw[5] != 1) return Result<List<ElfProgramHeader>>.Fail("only little-endian 64-bit elf files are supported");
        ulong offset = BinaryPrimitives.ReadUInt64LittleEndian(raw.AsSpan(0x20));
        int entrySize = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(0x36)), count = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(0x38));
        if (entrySize != Size) return Result<List<ElfProgramHeader>>.Fail($"program header entry size is {entrySize}, expected {Size}");
        if (offset > (ulong)raw.Length || offset + (ulong)count * Size > (ulong)raw.Length)
            return Result<List<ElfProgramHeader>>.Fail("program header table lies outside the file");
        var headers = new List<ElfProgramHeader>(count);
        for (int i = 0; i < count; i++) headers.Add(Parse(raw.AsSpan((int)offset + i * Size)));
        return Result<List<ElfProgramHeader>>.Ok(headers);
    }

    public void WriteTo(Span<byte> span)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(span, Type);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], Flags);
        BinaryPrimitives.WriteUInt64LittleEndian(span[8..], Offset);
        BinaryPrimitives.WriteUInt64LittleEndian(span[16..], VAddr);
        BinaryPrimitives.WriteUInt64LittleEndian(span[24..], PAddr);
        BinaryPrimitives.WriteUInt64LittleEndian(span[32..], FileSize);
        BinaryPrimitives.WriteUInt64LittleEndian(span[40..], MemSize);
        BinaryPrimitives.WriteUInt64LittleEndian(span[48..], Align);
    }

    private static ElfProgramHeader Parse(ReadOnlySpan<byte> span) => new(
        BinaryPrimitives.ReadUInt32LittleEndian(span),
        BinaryPrimitives.ReadUInt32LittleEndian(span[4..]),
        BinaryPrimitives.ReadUInt64LittleEndian(span[8..]),
        BinaryPrimitives.ReadUInt64LittleEndian(span[16..]),
        BinaryPrimitives.ReadUInt64LittleEndian(span[24..]),
        BinaryPrimitives.ReadUInt64LittleEndian(span[32..]),
        BinaryPrimitives.ReadUInt64LittleEndian(span[40..]),
        BinaryPrimitives.ReadUInt64LittleEndian(span[48..]));
}
