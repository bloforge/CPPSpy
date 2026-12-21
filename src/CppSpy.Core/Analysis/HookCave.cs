using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class HookCave
{
    public const int EntrySize = 16;
    public const ulong SlotSize = 0x400;
    private const ulong Align = 0x10000;
    private const ulong HeaderReserve = 0x1000;
    private const ulong TrampolineSize = 0x100;
    private const int PhdrSize = 56;

    public static ulong Base(BinaryImage image)
    {
        ulong end = image.Segments.Where(s => s.Type == "LOAD").Select(s => s.Addr + s.MemSize).DefaultIfEmpty(0UL).Max();
        return AlignUp(end, Align);
    }

    public static ulong SlotAddress(BinaryImage image, int slot) => Base(image) + HeaderReserve + (ulong)slot * SlotSize;

    public static int FreeSlot(IEnumerable<(int Start, int Count)> taken, int count)
    {
        int next = 0;
        foreach (var (start, length) in taken.OrderBy(range => range.Start))
        {
            if (next + count <= start) return next;
            next = Math.Max(next, start + length);
        }
        return next;
    }

    public static Result<CustomHookBuild> Build(BinaryImage image, CustomHook hook)
    {
        if (ArchGate.Refusal(image, "custom hooks") is { } refusal) return Result<CustomHookBuild>.Fail(refusal);
        if (hook.Replace) return BuildReplacement(image, hook);
        ulong slotAddress = SlotAddress(image, hook.Slot);
        var trampoline = Relocate(hook.Original, hook.Method, slotAddress);
        if (!trampoline.IsOk) return Result<CustomHookBuild>.Fail(trampoline.Error!);
        if ((ulong)trampoline.Value!.Length > TrampolineSize) return Result<CustomHookBuild>.Fail("the first instructions of this method are too large to move");

        ulong codeAddress = slotAddress + TrampolineSize;
        string text = hook.Text
            .Replace("{original}", $"0x{slotAddress:X}", StringComparison.Ordinal)
            .Replace("{method}", $"0x{hook.Method:X}", StringComparison.Ordinal);
        var code = Arm64Body.Assemble(text, codeAddress);
        if (!code.IsOk) return Result<CustomHookBuild>.Fail(code.Error!);
        if ((ulong)code.Value!.Length > SlotSize - TrampolineSize) return Result<CustomHookBuild>.Fail($"hook code is too long ({code.Value.Length} bytes, limit {SlotSize - TrampolineSize})");

        var slot = new byte[SlotSize];
        trampoline.Value.CopyTo(slot, 0);
        code.Value.CopyTo(slot, (int)TrampolineSize);
        return Result<CustomHookBuild>.Ok(new CustomHookBuild(AbsoluteJump(codeAddress, link: false), slot));
    }

    private static Result<CustomHookBuild> BuildReplacement(BinaryImage image, CustomHook hook)
    {
        ulong slotAddress = SlotAddress(image, hook.Slot);
        var code = Arm64Body.Assemble(hook.Text, slotAddress);
        if (!code.IsOk) return Result<CustomHookBuild>.Fail(code.Error!);
        if ((ulong)code.Value!.Length > SlotSize) return Result<CustomHookBuild>.Fail($"edited code is too long ({code.Value.Length} bytes, limit {SlotSize} bytes or {SlotSize / 4} instructions)");
        if (!EndsInJump(code.Value)) return Result<CustomHookBuild>.Fail("edited code must end with ret, a jump, a call or brk, or it runs past its end");
        var slot = new byte[SlotSize];
        code.Value.CopyTo(slot, 0);
        return Result<CustomHookBuild>.Ok(new CustomHookBuild(AbsoluteJump(slotAddress, link: false), slot));
    }

    private static bool EndsInJump(byte[] code)
    {
        if (code.Length < 4) return false;
        uint last = BinaryPrimitives.ReadUInt32LittleEndian(code.AsSpan(code.Length - 4));
        bool isBreak = (last & 0xFFE0001F) == 0xD4200000;
        return A64.IsRet(last) || A64.IsBr(last) || A64.IsB(last) || A64.IsBl(last) || A64.IsBlr(last) || isBreak;
    }

    public static int Units(IReadOnlyList<CustomHook> hooks, IReadOnlyList<(int Slot, byte[] Code)> blocks)
    {
        int units = hooks.Select(h => h.Slot + 1).Append(0).Max();
        return blocks.Select(block => block.Slot + (int)((ulong)block.Code.Length / SlotSize)).Append(units).Max();
    }

    public static ulong DataAddress(BinaryImage image, IReadOnlyList<CustomHook> hooks, IReadOnlyList<(int Slot, byte[] Code)> blocks) =>
        AlignUp(Base(image) + HeaderReserve + (ulong)Units(hooks, blocks) * SlotSize, Align);

    public static Result<byte[]> Slots(BinaryImage image, IReadOnlyList<CustomHook> hooks, IReadOnlyList<(int Slot, byte[] Code)> blocks)
    {
        var segment = new byte[(int)HeaderReserve + Units(hooks, blocks) * (int)SlotSize];
        foreach (var hook in hooks)
        {
            var built = Build(image, hook);
            if (!built.IsOk) return Result<byte[]>.Fail($"{hook.Name}: {built.Error}");
            built.Value!.Code.CopyTo(segment, (int)(HeaderReserve + (ulong)hook.Slot * SlotSize));
        }
        foreach (var (slot, code) in blocks) code.CopyTo(segment, (int)(HeaderReserve + (ulong)slot * SlotSize));
        return Result<byte[]>.Ok(segment);
    }

    public static Result<byte[]> Extend(BinaryImage image, byte[] raw, IReadOnlyList<CustomHook> hooks) => Extend(image, raw, hooks, Array.Empty<(int Slot, byte[] Code)>());

    public static Result<byte[]> Extend(BinaryImage image, byte[] raw, IReadOnlyList<CustomHook> hooks, IReadOnlyList<(int Slot, byte[] Code)> blocks, byte[]? data = null)
    {
        if (hooks.Count == 0 && blocks.Count == 0 && data is null) return Result<byte[]>.Ok(raw);
        if (data is { Length: 0 }) return Result<byte[]>.Fail("data segment is empty");
        if (raw.Length < 64) return Result<byte[]>.Fail("file is too small to be an elf library");
        ulong phoff = BinaryPrimitives.ReadUInt64LittleEndian(raw.AsSpan(0x20));
        int phentsize = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(0x36));
        int phnum = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(0x38));
        if (phentsize != PhdrSize || phoff + (ulong)(phnum * PhdrSize) > (ulong)raw.Length) return Result<byte[]>.Fail("program header table lies outside the file");
        int added = data is null ? 1 : 2;
        if ((ulong)((phnum + added) * PhdrSize) > HeaderReserve) return Result<byte[]>.Fail("too many program headers");

        ulong vaddr = Base(image);
        ulong fileOffset = AlignUp((ulong)raw.Length, Align);
        ulong size = HeaderReserve + (ulong)Units(hooks, blocks) * SlotSize;
        ulong dataFileOffset = AlignUp(fileOffset + size, Align);
        ulong dataVaddr = DataAddress(image, hooks, blocks);

        var segment = new byte[size];
        var headers = new List<byte[]>();
        int lastLoad = -1;
        for (int i = 0; i < phnum; i++)
        {
            var entry = raw.AsSpan((int)phoff + i * PhdrSize, PhdrSize).ToArray();
            uint type = BinaryPrimitives.ReadUInt32LittleEndian(entry);
            if (type == 1) lastLoad = headers.Count;
            if (type == 6)
            {
                ulong tableSize = (ulong)((phnum + added) * PhdrSize);
                BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(8), fileOffset);
                BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(16), vaddr);
                BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(24), vaddr);
                BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(32), tableSize);
                BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(40), tableSize);
            }
            headers.Add(entry);
        }
        if (lastLoad < 0) return Result<byte[]>.Fail("the library has no loadable segment");

        var loads = new List<byte[]> { LoadHeader(fileOffset, vaddr, size, 5) };
        if (data is not null) loads.Add(LoadHeader(dataFileOffset, dataVaddr, (ulong)data.Length, 6));
        headers.InsertRange(lastLoad + 1, loads);
        for (int i = 0; i < headers.Count; i++) headers[i].CopyTo(segment, i * PhdrSize);

        foreach (var hook in hooks)
        {
            var built = Build(image, hook);
            if (!built.IsOk) return Result<byte[]>.Fail($"{hook.Name}: {built.Error}");
            built.Value!.Code.CopyTo(segment, (int)(HeaderReserve + (ulong)hook.Slot * SlotSize));
        }
        foreach (var (slot, code) in blocks) code.CopyTo(segment, (int)(HeaderReserve + (ulong)slot * SlotSize));

        ulong total = data is null ? fileOffset + size : dataFileOffset + (ulong)data.Length;
        var output = new byte[total];
        raw.CopyTo(output, 0);
        segment.CopyTo(output, (int)fileOffset);
        data?.CopyTo(output, (int)dataFileOffset);
        BinaryPrimitives.WriteUInt64LittleEndian(output.AsSpan(0x20), fileOffset);
        BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(0x38), (ushort)headers.Count);
        return Result<byte[]>.Ok(output);
    }

    private static byte[] LoadHeader(ulong offset, ulong vaddr, ulong size, uint flags)
    {
        var load = new byte[PhdrSize];
        BinaryPrimitives.WriteUInt32LittleEndian(load, 1);
        BinaryPrimitives.WriteUInt32LittleEndian(load.AsSpan(4), flags);
        BinaryPrimitives.WriteUInt64LittleEndian(load.AsSpan(8), offset);
        BinaryPrimitives.WriteUInt64LittleEndian(load.AsSpan(16), vaddr);
        BinaryPrimitives.WriteUInt64LittleEndian(load.AsSpan(24), vaddr);
        BinaryPrimitives.WriteUInt64LittleEndian(load.AsSpan(32), size);
        BinaryPrimitives.WriteUInt64LittleEndian(load.AsSpan(40), size);
        BinaryPrimitives.WriteUInt64LittleEndian(load.AsSpan(48), Align);
        return load;
    }

    internal static Result<byte[]> Relocate(byte[] original, ulong from, ulong to)
    {
        if (original.Length != EntrySize) return Result<byte[]>.Fail("saved original bytes are the wrong size");
        var output = new List<uint>();
        for (int i = 0; i < EntrySize / 4; i++)
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(original.AsSpan(i * 4));
            ulong pc = from + (ulong)(i * 4);
            if (A64.IsBCond(word) || A64.IsCbzCbnz(word) || A64.IsTbzTbnz(word))
            {
                ulong target = A64.BranchTarget(pc, word)!.Value;
                if (A64.IsBCond(word) && (word & 0xF) >= 14) output.AddRange(Words(AbsoluteJump(target, link: false)));
                else
                {
                    output.Add(InvertSkip(word));
                    output.AddRange(Words(AbsoluteJump(target, link: false)));
                }
            }
            else if (A64.IsAdrp(word)) output.AddRange(LoadConstant(A64.Rd(word), A64.AdrpTarget(pc, word)));
            else if (A64.IsAdr(word)) output.AddRange(LoadConstant(A64.Rd(word), A64.AdrTarget(pc, word)));
            else if (IsLiteralLoad(word))
            {
                output.AddRange(LoadConstant(17, A64.LdrLiteralTarget(pc, word)));
                output.Add(LiteralLoadFromX17(word));
            }
            else if (A64.IsB(word) || A64.IsBl(word))
            {
                ulong target = A64.BranchTarget(pc, word)!.Value;
                output.AddRange(Words(AbsoluteJump(target, link: A64.IsBl(word))));
            }
            else output.Add(word);
        }
        output.AddRange(Words(AbsoluteJump(from + EntrySize, link: false)));
        var bytes = new byte[output.Count * 4];
        for (int i = 0; i < output.Count; i++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), output[i]);
        return Result<byte[]>.Ok(bytes);
    }

    private static bool IsLiteralLoad(uint word) =>
        (word & 0x3B000000) == 0x18000000 && ((word & 0x04000000) == 0 || (word >> 30) != 3);

    private static uint LiteralLoadFromX17(uint word)
    {
        uint opc = word >> 30;
        uint form = (word & 0x04000000) == 0
            ? opc switch { 0 => 0xB9400000u, 1 => 0xF9400000u, 2 => 0xB9800000u, _ => 0xF9800000u }
            : opc switch { 0 => 0xBD400000u, 1 => 0xFD400000u, _ => 0x3DC00000u };
        return form | (17u << 5) | (word & 0x1F);
    }

    private static uint InvertSkip(uint word)
    {
        const uint skip = 5;
        if (A64.IsBCond(word)) return (word & ~(0x7FFFFu << 5) & ~0xFu) | (skip << 5) | ((word & 0xF) ^ 1);
        if (A64.IsCbzCbnz(word)) return ((word & ~(0x7FFFFu << 5)) | (skip << 5)) ^ (1u << 24);
        return ((word & ~(0x3FFFu << 5)) | (skip << 5)) ^ (1u << 24);
    }

    private static IEnumerable<uint> LoadConstant(int register, ulong value)
    {
        yield return 0x58000040u | (uint)register;
        yield return 0x14000003u;
        yield return (uint)value;
        yield return (uint)(value >> 32);
    }

    internal static byte[] AbsoluteJump(ulong target, bool link)
    {
        var words = new List<uint> { 0x58000051, 0xD61F0220, (uint)target, (uint)(target >> 32) };
        if (link) words = new List<uint> { 0x58000071, 0xD63F0220, 0x14000003, (uint)target, (uint)(target >> 32) };
        var bytes = new byte[words.Count * 4];
        for (int i = 0; i < words.Count; i++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
        return bytes;
    }

    private static IEnumerable<uint> Words(byte[] bytes)
    {
        for (int i = 0; i < bytes.Length; i += 4) yield return BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i));
    }

    private static ulong AlignUp(ulong value, ulong align) => (value + align - 1) & ~(align - 1);
}
