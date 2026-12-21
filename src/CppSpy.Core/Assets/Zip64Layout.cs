using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

internal static class Zip64Layout
{
    public const uint RecordSignature = 0x06064B50;
    public const uint LocatorSignature = 0x07064B50;
    public const int RecordSize = 56;
    public const int LocatorSize = 20;
    public const int RecordOffsetField = 48;
    public const int LocatorRecordField = 8;
    public const ushort ExtraId = 0x0001;
    public const ushort VersionNeeded = 45;
    public const uint Sentinel32 = uint.MaxValue;
    public const ushort Sentinel16 = ushort.MaxValue;

    public static byte[] Record(long count, long directorySize, long directoryOffset)
    {
        var record = new byte[RecordSize];
        BinaryPrimitives.WriteUInt32LittleEndian(record, RecordSignature);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(4), (ulong)(RecordSize - 12));
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(12), VersionNeeded);
        BinaryPrimitives.WriteUInt16LittleEndian(record.AsSpan(14), VersionNeeded);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(24), (ulong)count);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(32), (ulong)count);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(40), (ulong)directorySize);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(RecordOffsetField), (ulong)directoryOffset);
        return record;
    }

    public static byte[] Locator(long recordOffset)
    {
        var locator = new byte[LocatorSize];
        BinaryPrimitives.WriteUInt32LittleEndian(locator, LocatorSignature);
        BinaryPrimitives.WriteUInt64LittleEndian(locator.AsSpan(8), (ulong)recordOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(locator.AsSpan(16), 1);
        return locator;
    }

    public static bool IsRecord(ReadOnlySpan<byte> bytes) => bytes.Length >= RecordSize && BinaryPrimitives.ReadUInt32LittleEndian(bytes) == RecordSignature;

    public static byte[] Extra(params long[] values)
    {
        var extra = new byte[4 + values.Length * 8];
        BinaryPrimitives.WriteUInt16LittleEndian(extra, ExtraId);
        BinaryPrimitives.WriteUInt16LittleEndian(extra.AsSpan(2), (ushort)(values.Length * 8));
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteUInt64LittleEndian(extra.AsSpan(4 + i * 8), (ulong)values[i]);
        return extra;
    }

    public static bool TryExtraValues(ReadOnlySpan<byte> extra, int count, out long[] values)
    {
        values = new long[count];
        int at = 0;
        while (at + 4 <= extra.Length)
        {
            ushort id = BinaryPrimitives.ReadUInt16LittleEndian(extra[at..]);
            int size = BinaryPrimitives.ReadUInt16LittleEndian(extra[(at + 2)..]);
            if (at + 4 + size > extra.Length) return false;
            if (id == ExtraId)
            {
                if (size < count * 8) return false;
                for (int i = 0; i < count; i++) values[i] = (long)BinaryPrimitives.ReadUInt64LittleEndian(extra[(at + 4 + i * 8)..]);
                return true;
            }
            at += 4 + size;
        }
        return count == 0;
    }
}
