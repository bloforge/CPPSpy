using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Scripting.Metadata;

public sealed class ElfTransaction
{
    public const ulong SegmentAlign = 0x10000;
    public const ulong RelativeType = 1027;

    private const ulong HeaderReserve = 0x1000;
    private const ulong RelaEntrySize = 24;
    private const long DtNull = 0, DtRela = 7, DtRelaSize = 8, DtRelaEnt = 9, DtRelrSize = 35, DtRelr = 36;
    private static readonly long[] PackedTags = [0x6000000F, 0x60000010, 0x60000011, 0x60000012, 0x6FFFE000, 0x6FFFE001];

    private readonly byte[] _raw;
    private readonly string? _setupError;
    private readonly ulong _codeBase, _codeCapacity, _dataBase;
    private readonly List<byte> _code = [];
    private readonly List<(ulong Address, byte[] Bytes)> _writes = [];
    private readonly List<(ulong Slot, ulong Target)> _pointers = [];
    private ulong _dataNext;

    public ElfTransaction(byte[] raw, ulong codeCapacity = 0x40000)
    {
        _raw = raw;
        ulong loadEnd = 0;
        var headers = ElfProgramHeader.Read(raw);
        if (headers.IsOk)
            foreach (var header in headers.Value!.Where(h => h.Type == ElfProgramHeader.TypeLoad))
                loadEnd = Math.Max(loadEnd, header.VAddr + header.MemSize);
        else _setupError = headers.Error;
        _codeCapacity = AlignUp(codeCapacity, 0x1000);
        _codeBase = AlignUp(loadEnd, SegmentAlign);
        _dataBase = _codeBase + AlignUp(_codeCapacity, SegmentAlign);
        _dataNext = _dataBase + HeaderReserve;
    }

    public Result<ulong> AddCode(byte[] code)
    {
        if (_setupError is not null) return Result<ulong>.Fail(_setupError);
        int pad = (16 - _code.Count % 16) % 16;
        if ((ulong)(_code.Count + pad + code.Length) > _codeCapacity) return Result<ulong>.Fail("code does not fit in the new segment");
        _code.AddRange(new byte[pad]);
        ulong address = _codeBase + (ulong)_code.Count;
        _code.AddRange(code);
        return Result<ulong>.Ok(address);
    }

    public ulong CodeBase => _codeBase;

    public Result<ulong> ReserveCode(ulong size)
    {
        if (_setupError is not null) return Result<ulong>.Fail(_setupError);
        ulong pad = (16 - (ulong)_code.Count % 16) % 16;
        if ((ulong)_code.Count + pad + size > _codeCapacity) return Result<ulong>.Fail("code does not fit in the new segment");
        _code.AddRange(new byte[pad + size]);
        return Result<ulong>.Ok(_codeBase + (ulong)_code.Count - size);
    }

    public Result<ulong> AddData(int size, ulong align = 8)
    {
        if (_setupError is not null) return Result<ulong>.Fail(_setupError);
        if (size < 0 || align == 0 || (align & (align - 1)) != 0) return Result<ulong>.Fail("data size or alignment is invalid");
        ulong address = AlignUp(_dataNext, align);
        _dataNext = address + (ulong)size;
        return Result<ulong>.Ok(address);
    }

    public void Write(ulong address, byte[] bytes) => _writes.Add((address, bytes));

    public void Pointer(ulong slot, ulong target)
    {
        _pointers.Add((slot, target));
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, target);
        _writes.Add((slot, bytes));
    }

    public Result<byte[]> Commit()
    {
        if (_setupError is not null) return Result<byte[]>.Fail(_setupError);
        var headers = ElfProgramHeader.Read(_raw);
        if (!headers.IsOk) return Result<byte[]>.Fail(headers.Error!);
        var oldHeaders = headers.Value!;
        var dynamic = oldHeaders.FirstOrDefault(h => h.Type == ElfProgramHeader.TypeDynamic);
        if (dynamic.Type != ElfProgramHeader.TypeDynamic) return Result<byte[]>.Fail("library has no dynamic segment");
        var tags = ReadTags(dynamic);
        if (!tags.IsOk) return Result<byte[]>.Fail(tags.Error!);
        bool relocate = _pointers.Count > 0;
        var table = Array.Empty<byte>();
        if (relocate)
        {
            var relocations = RelocationTable(tags.Value!, oldHeaders);
            if (!relocations.IsOk) return Result<byte[]>.Fail(relocations.Error!);
            table = relocations.Value!;
        }

        bool hasCode = _code.Count > 0;
        ulong codeFile = AlignUp((ulong)_raw.Length, SegmentAlign), codeUsed = (ulong)_code.Count;
        ulong dataFile = hasCode ? AlignUp(codeFile + codeUsed, SegmentAlign) : codeFile;
        ulong relaVAddr = AlignUp(_dataNext, 8);
        ulong dataSize = relaVAddr + (ulong)table.Length - _dataBase;
        ulong outputSize = dataFile + dataSize;

        var newHeaders = new List<ElfProgramHeader>(oldHeaders);
        int lastLoad = newHeaders.FindLastIndex(h => h.Type == ElfProgramHeader.TypeLoad);
        if (lastLoad < 0) return Result<byte[]>.Fail("library has no loadable segment");
        int phdrCount = newHeaders.Count + (hasCode ? 2 : 1);
        if ((ulong)phdrCount * ElfProgramHeader.Size > HeaderReserve) return Result<byte[]>.Fail("too many program headers for the new segments");
        ulong phdrBytes = (ulong)phdrCount * ElfProgramHeader.Size;
        for (int i = 0; i < newHeaders.Count; i++)
            if (newHeaders[i].Type == ElfProgramHeader.TypePhdr)
                newHeaders[i] = newHeaders[i] with { Offset = dataFile, VAddr = _dataBase, PAddr = _dataBase, FileSize = phdrBytes, MemSize = phdrBytes, Align = 8 };
        var added = new List<ElfProgramHeader>();
        if (hasCode) added.Add(new ElfProgramHeader(ElfProgramHeader.TypeLoad, ElfProgramHeader.FlagRead | ElfProgramHeader.FlagExecute, codeFile, _codeBase, _codeBase, codeUsed, codeUsed, SegmentAlign));
        added.Add(new ElfProgramHeader(ElfProgramHeader.TypeLoad, ElfProgramHeader.FlagRead | ElfProgramHeader.FlagWrite, dataFile, _dataBase, _dataBase, dataSize, dataSize, SegmentAlign));
        newHeaders.InsertRange(lastLoad + 1, added);

        var output = new byte[outputSize];
        _raw.CopyTo(output, 0);
        if (hasCode) _code.ToArray().CopyTo(output, (int)codeFile);
        for (int i = 0; i < newHeaders.Count; i++) newHeaders[i].WriteTo(output.AsSpan((int)dataFile + i * ElfProgramHeader.Size));
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(0x20), dataFile);
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(0x38), (ushort)newHeaders.Count);
        table.CopyTo(output, (int)(dataFile + relaVAddr - _dataBase));

        var segments = new List<Mapped>();
        foreach (var header in oldHeaders.Where(h => h.Type == ElfProgramHeader.TypeLoad)) segments.Add(new Mapped(header.VAddr, header.Offset, header.FileSize));
        if (hasCode) segments.Add(new Mapped(_codeBase, codeFile, codeUsed));
        segments.Add(new Mapped(_dataBase, dataFile, dataSize));

        if (relocate)
        {
            PatchDynamic(output, dynamic, relaVAddr, (ulong)table.Length);
            PatchRelaSection(output, relaVAddr, dataFile + (relaVAddr - _dataBase), (ulong)table.Length);
        }

        foreach (var (address, bytes) in _writes)
        {
            if (Map(segments, address, (ulong)bytes.Length) is not { } offset)
                return Result<byte[]>.Fail($"write to 0x{address:X} is outside the loadable file data");
            bytes.CopyTo(output, (int)offset);
        }
        return Result<byte[]>.Ok(output);
    }

    private Result<byte[]> RelocationTable(List<DynamicTag> tags, List<ElfProgramHeader> oldHeaders)
    {
        if (Unsupported(tags) is { } unsupported) return Result<byte[]>.Fail(unsupported);
        if (tags.FirstOrDefault(t => t.Type == DtRela) is not { Type: DtRela } relaTag) return Result<byte[]>.Fail("library has no DT_RELA table");
        if (tags.FirstOrDefault(t => t.Type == DtRelaSize) is not { Type: DtRelaSize } relaSizeTag) return Result<byte[]>.Fail("library has no DT_RELASZ");
        ulong relaSize = (ulong)relaSizeTag.Value;
        if (relaSize % RelaEntrySize != 0) return Result<byte[]>.Fail("relocation table size is not a multiple of 24");
        var oldTable = ReadOldBytes(oldHeaders, (ulong)relaTag.Value, relaSize);
        if (!oldTable.IsOk) return Result<byte[]>.Fail(oldTable.Error!);
        return Result<byte[]>.Ok(PointerTable(oldTable.Value!));
    }

    private byte[] PointerTable(byte[] oldTable)
    {
        var table = (byte[])oldTable.Clone();
        var existing = new Dictionary<ulong, int>();
        for (int at = 0; at + (int)RelaEntrySize <= table.Length; at += (int)RelaEntrySize)
            if (BinaryPrimitives.ReadUInt64LittleEndian(table.AsSpan(at + 8)) == RelativeType)
                existing.TryAdd(BinaryPrimitives.ReadUInt64LittleEndian(table.AsSpan(at)), at + 16);

        var appended = new List<(ulong Slot, ulong Target)>();
        var appendedAt = new Dictionary<ulong, int>();
        foreach (var (slot, target) in _pointers)
        {
            if (existing.TryGetValue(slot, out int addendAt))
            {
                BinaryPrimitives.WriteUInt64LittleEndian(table.AsSpan(addendAt), target);
                continue;
            }
            if (appendedAt.TryGetValue(slot, out int index)) appended[index] = (slot, target);
            else
            {
                appendedAt[slot] = appended.Count;
                appended.Add((slot, target));
            }
        }

        Array.Resize(ref table, table.Length + appended.Count * (int)RelaEntrySize);
        for (int i = 0; i < appended.Count; i++)
        {
            int at = oldTable.Length + i * (int)RelaEntrySize;
            BinaryPrimitives.WriteUInt64LittleEndian(table.AsSpan(at), appended[i].Slot);
            BinaryPrimitives.WriteUInt64LittleEndian(table.AsSpan(at + 8), RelativeType);
            BinaryPrimitives.WriteUInt64LittleEndian(table.AsSpan(at + 16), appended[i].Target);
        }
        return table;
    }

    private readonly record struct Mapped(ulong VAddr, ulong Offset, ulong Size);

    private readonly record struct DynamicTag(long Type, long Value);

    private static ulong AlignUp(ulong value, ulong align) => (value + align - 1) / align * align;

    private static ulong? Map(List<Mapped> segments, ulong address, ulong length)
    {
        foreach (var segment in segments)
            if (address >= segment.VAddr && address + length <= segment.VAddr + segment.Size) return segment.Offset + (address - segment.VAddr);
        return null;
    }

    private Result<List<DynamicTag>> ReadTags(ElfProgramHeader dynamic)
    {
        var tags = new List<DynamicTag>();
        if (dynamic.Offset + dynamic.FileSize > (ulong)_raw.Length) return Result<List<DynamicTag>>.Fail("dynamic segment lies outside the file");
        for (ulong at = dynamic.Offset; at + 16 <= dynamic.Offset + dynamic.FileSize; at += 16)
        {
            long tag = BinaryPrimitives.ReadInt64LittleEndian(_raw.AsSpan((int)at)), value = BinaryPrimitives.ReadInt64LittleEndian(_raw.AsSpan((int)at + 8));
            if (tag == DtNull) break;
            tags.Add(new DynamicTag(tag, value));
        }
        return Result<List<DynamicTag>>.Ok(tags);
    }

    private static string? Unsupported(List<DynamicTag> tags)
    {
        if (tags.Any(t => t.Type is DtRelr or DtRelrSize && t.Value != 0)) return "library uses relr relocations, which are not supported";
        if (tags.Any(t => PackedTags.Contains(t.Type) && t.Value != 0)) return "library uses android packed relocations, which are not supported";
        if (tags.FirstOrDefault(t => t.Type == DtRelaEnt) is { Type: DtRelaEnt } entry && entry.Value != (long)RelaEntrySize)
            return "relocation entries are not 24 bytes";
        return null;
    }

    private Result<byte[]> ReadOldBytes(List<ElfProgramHeader> headers, ulong address, ulong length)
    {
        if (length == 0) return Result<byte[]>.Ok(Array.Empty<byte>());
        var segments = headers.Where(h => h.Type == ElfProgramHeader.TypeLoad).Select(h => new Mapped(h.VAddr, h.Offset, h.FileSize)).ToList();
        if (Map(segments, address, length) is not { } offset || offset + length > (ulong)_raw.Length)
            return Result<byte[]>.Fail("relocation table lies outside the file");
        return Result<byte[]>.Ok(_raw.AsSpan((int)offset, (int)length).ToArray());
    }

    private static void PatchDynamic(byte[] output, ElfProgramHeader dynamic, ulong relaVAddr, ulong relaSize)
    {
        for (ulong at = dynamic.Offset; at + 16 <= dynamic.Offset + dynamic.FileSize; at += 16)
        {
            long tag = BinaryPrimitives.ReadInt64LittleEndian(output.AsSpan((int)at));
            if (tag == DtNull) break;
            if (tag == DtRela) BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan((int)at + 8), relaVAddr);
            if (tag == DtRelaSize) BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan((int)at + 8), relaSize);
        }
    }

    private static void PatchRelaSection(byte[] output, ulong relaVAddr, ulong relaOffset, ulong relaSize)
    {
        ulong sectionOffset = BinaryPrimitives.ReadUInt64LittleEndian(output.AsSpan(0x28));
        int entrySize = BinaryPrimitives.ReadUInt16LittleEndian(output.AsSpan(0x3A)), count = BinaryPrimitives.ReadUInt16LittleEndian(output.AsSpan(0x3C));
        int nameIndex = BinaryPrimitives.ReadUInt16LittleEndian(output.AsSpan(0x3E));
        if (sectionOffset == 0 || entrySize < 64 || count == 0 || nameIndex >= count) return;
        if (sectionOffset + (ulong)count * (ulong)entrySize > (ulong)output.Length) return;
        ulong names = BinaryPrimitives.ReadUInt64LittleEndian(output.AsSpan((int)sectionOffset + nameIndex * entrySize + 24));
        for (int i = 0; i < count; i++)
        {
            int at = (int)sectionOffset + i * entrySize;
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(output.AsSpan(at + 4));
            if (type != 4) continue;
            int nameAt = (int)names + (int)BinaryPrimitives.ReadUInt32LittleEndian(output.AsSpan(at));
            if (nameAt < 0 || nameAt >= output.Length || ReadName(output, nameAt) != ".rela.dyn") continue;
            BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(at + 16), relaVAddr);
            BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(at + 24), relaOffset);
            BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(at + 32), relaSize);
            return;
        }
    }

    private static string ReadName(byte[] output, int at)
    {
        int end = at;
        while (end < output.Length && output[end] != 0 && end - at < 256) end++;
        return Encoding.ASCII.GetString(output, at, end - at);
    }
}
