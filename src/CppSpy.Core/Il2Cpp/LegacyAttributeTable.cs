using System.Buffers.Binary;

namespace CppSpy.Core.Il2Cpp;

internal sealed class LegacyAttributeTable
{
    private const int HeaderSlotsStart = 8;
    private const int SlotSize = 8;
    private const int LegacyAttributeInfoSlot = 26;
    private const int ModernAttributeInfoSlot = 24;
    private const int EntrySize = 12;

    private readonly Dictionary<(int Image, uint Token), (int Start, int Count)> _ranges = new();
    private readonly int[] _typeIndices;

    private LegacyAttributeTable(int[] typeIndices) => _typeIndices = typeIndices;

    public static LegacyAttributeTable Read(byte[] data, int version, ImageDef[] images)
    {
        if (version < 24 || version >= 29) return new LegacyAttributeTable([]);
        int infoSlot = version <= 26 ? LegacyAttributeInfoSlot : ModernAttributeInfoSlot;
        var (infoOffset, infoSize) = Section(data, infoSlot);
        var (typesOffset, typesSize) = Section(data, infoSlot + 1);
        if (infoOffset < 0 || typesOffset < 0) return new LegacyAttributeTable([]);

        var table = new LegacyAttributeTable(ReadInts(data, typesOffset, typesSize));
        int entryCount = infoSize / EntrySize;
        var entries = new (uint Token, int Start, int Count)[entryCount];
        for (int i = 0; i < entryCount; i++)
        {
            int at = infoOffset + i * EntrySize;
            entries[i] = (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at)), BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 4)), BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 8)));
        }

        for (int image = 0; image < images.Length; image++)
        {
            var definition = images[image];
            if (definition.CustomAttributeCount == 0 || definition.CustomAttributeStart < 0) continue;
            if ((long)definition.CustomAttributeStart + definition.CustomAttributeCount > entryCount) continue;
            for (int k = 0; k < definition.CustomAttributeCount; k++)
            {
                var entry = entries[definition.CustomAttributeStart + k];
                table._ranges.TryAdd((image, entry.Token), (entry.Start, entry.Count));
            }
        }
        return table;
    }

    public IReadOnlyList<int> TypesOf(int image, uint token)
    {
        if (image < 0 || !_ranges.TryGetValue((image, token), out var range)) return [];
        if (range.Start < 0 || range.Count <= 0 || (long)range.Start + range.Count > _typeIndices.Length) return [];
        return _typeIndices.AsSpan(range.Start, range.Count).ToArray();
    }

    private static (int Offset, int Size) Section(byte[] data, int slot)
    {
        int at = HeaderSlotsStart + slot * SlotSize;
        if (at + SlotSize > data.Length) return (-1, 0);
        int offset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at)), size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 4));
        if (offset < 0 || size < 0 || (long)offset + size > data.Length) return (-1, 0);
        return (offset, size);
    }

    private static int[] ReadInts(byte[] data, int offset, int size)
    {
        var values = new int[size / 4];
        for (int i = 0; i < values.Length; i++) values[i] = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(offset + i * 4));
        return values;
    }
}
