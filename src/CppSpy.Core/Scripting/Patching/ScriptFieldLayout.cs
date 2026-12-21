namespace CppSpy.Core.Scripting.Patching;

internal static class ScriptFieldLayout
{
    private const uint ObjectHeader = 0x10;

    public static (IReadOnlyList<int> Offsets, uint InstanceSize) Place(uint parentSize, IReadOnlyList<(uint Size, uint Align)> fields)
    {
        uint cursor = AlignUp(parentSize, 8);
        var offsets = new List<int>(fields.Count);
        foreach (var (size, align) in fields)
        {
            cursor = AlignUp(cursor, Math.Max(align, 1));
            offsets.Add((int)cursor);
            cursor += size;
        }
        return (offsets, Math.Max(AlignUp(cursor, 1), ObjectHeader));
    }

    private static uint AlignUp(uint value, uint align) => align <= 1 ? value : (value + align - 1) / align * align;
}
