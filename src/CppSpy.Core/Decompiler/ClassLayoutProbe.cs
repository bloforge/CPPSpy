using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Decompiler;

public static class ClassLayoutProbe
{
    private const string StaticFieldDataExport = "il2cpp_class_get_static_field_data";

    public static ClassLayoutInfo Detect(BinaryImage image)
    {
        var export = image.Exports.FirstOrDefault(symbol => symbol.Name == StaticFieldDataExport);
        if (export is null || export.Size is 0 or > 64) return ClassLayoutInfo.Default;
        if (image.ReadAt(export.Addr, (int)export.Size) is not { } memory) return ClassLayoutInfo.Default;
        var words = new List<uint>();
        for (int i = 0; i + 4 <= memory.Length; i += 4) words.Add(BinaryPrimitives.ReadUInt32LittleEndian(memory.Span[i..]));
        return StaticFieldsOffset(words) is { } offset ? ClassLayoutInfo.Default with { StaticFields = offset } : ClassLayoutInfo.Default;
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
}
