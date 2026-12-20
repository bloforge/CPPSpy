using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Decompiler;

public static class ClassLayoutProbe
{
    private const string StaticFieldDataExport = "il2cpp_class_get_static_field_data";
    private const string VirtualMethodExport = "il2cpp_object_get_virtual_method";
    private const int VirtualMethodWindowWords = 64;
    private const int DispatchWindowSteps = 8;
    private const int VirtualInvokeDataMethodOffset = 8;

    public static ClassLayoutInfo Detect(BinaryImage image)
    {
        var defaults = ClassLayoutInfo.Default;
        return defaults with
        {
            StaticFields = StaticFieldsOffset(image) ?? defaults.StaticFields,
            VtableStart = VtableStart(image) ?? defaults.VtableStart,
        };
    }

    internal static int? StaticFieldsOffset(BinaryImage image)
    {
        var export = image.Exports.FirstOrDefault(symbol => symbol.Name == StaticFieldDataExport);
        if (export is null || export.Size is 0 or > 64) return null;
        if (image.ReadAt(export.Addr, (int)export.Size) is not { } memory) return null;
        return StaticFieldsOffset(ReadWords(memory.Span));
    }

    internal static int? VtableStart(BinaryImage image)
    {
        var export = image.Exports.FirstOrDefault(symbol => symbol.Name == VirtualMethodExport);
        if (export is null) return null;
        ulong address = export.Addr;
        for (int hop = 0; hop < 3; hop++)
        {
            if (image.ReadAt(address, 4) is not { } head) return null;
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(head.Span);
            if (!A64.IsB(word) || A64.BranchTarget(address, word) is not { } target) break;
            address = target;
        }
        if (image.ReadAt(address, VirtualMethodWindowWords * 4) is not { } memory) return null;
        return VtableStartFromCode(ReadWords(memory.Span), address);
    }

    internal static int? StaticFieldsOffset(IReadOnlyList<uint> words)
    {
        int index = 0;
        while (index < words.Count && A64.IsBtiOrHint(words[index])) index++;
        if (index + 1 >= words.Count) return null;
        uint load = words[index];
        if (!A64.IsLdrImm64(load) || (load & 0x3E0) != 0 || (load & 0x1F) != 0) return null;
        if (!A64.IsRet(words[index + 1])) return null;
        return (int)A64.LdrImm64Offset(load);
    }

    internal static int? VtableStartFromCode(IReadOnlyList<uint> words, ulong address)
    {
        int? found = null;
        for (int i = 0; i < words.Count; i++)
        {
            if (!IsIndexedAdd(words[i], out uint indexed)) continue;
            if (DispatchLoadDisplacement(words, address, i, indexed) is not { } start) continue;
            if (start < 0 || start % 8 != 0) return null;
            if (found is { } known && known != start) return null;
            found = start;
        }
        return found;
    }

    private static int? DispatchLoadDisplacement(IReadOnlyList<uint> words, ulong address, int index, uint reg)
    {
        long displacement = 0;
        int position = index + 1;
        for (int step = 0; step < DispatchWindowSteps && position < words.Count; step++)
        {
            uint word = words[position];
            if (IsAddImmediate(word, out uint destination, out uint source, out int immediate) && source == reg)
            {
                displacement += immediate;
                reg = destination;
                position++;
                continue;
            }
            if (IsLoadImmediate(word, out uint loadBase, out int offset) && loadBase == reg)
                return (int)(displacement + offset - VirtualInvokeDataMethodOffset);
            if (!A64.IsB(word) || A64.BranchTarget(address + (ulong)position * 4, word) is not { } target) return null;
            long next = (long)(target - address) / 4;
            if (target < address || next < 0 || next >= words.Count) return null;
            position = (int)next;
        }
        return null;
    }

    private static bool IsIndexedAdd(uint word, out uint destination)
    {
        destination = word & 31;
        return (word & 0xFFE0FC00) == 0x8B001000 || (word & 0xFFE0FC00) == 0x8B20D000;
    }

    private static bool IsAddImmediate(uint word, out uint destination, out uint source, out int immediate)
    {
        destination = word & 31;
        source = (word >> 5) & 31;
        immediate = (int)((word >> 10) & 0xFFF);
        return (word & 0xFFC00000) == 0x91000000;
    }

    private static bool IsLoadImmediate(uint word, out uint loadBase, out int offset)
    {
        loadBase = (word >> 5) & 31;
        offset = (int)A64.LdrImm64Offset(word);
        return A64.IsLdrImm64(word);
    }

    private static List<uint> ReadWords(ReadOnlySpan<byte> memory)
    {
        var words = new List<uint>(memory.Length / 4);
        for (int i = 0; i + 4 <= memory.Length; i += 4) words.Add(BinaryPrimitives.ReadUInt32LittleEndian(memory[i..]));
        return words;
    }
}
