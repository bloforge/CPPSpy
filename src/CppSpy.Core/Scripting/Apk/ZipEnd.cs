using System.Buffers.Binary;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Scripting.Apk;

internal sealed record ZipEnd(long CdOffset, long CdSize, long EndOffset, int Count)
{
    private const uint Signature = 0x06054B50;
    private const int Size = 22;
    private const int MaxTail = Size + 65535;

    public long OffsetField { get; private init; }

    public int OffsetWidth { get; private init; } = 4;

    public static Result<ZipEnd> Read(Stream stream)
    {
        long length = stream.Length;
        if (length < Size) return Result<ZipEnd>.Fail("file is too small to be a package");
        int tailSize = (int)Math.Min(length, MaxTail);
        long tailStart = length - tailSize;
        var tail = ReadAt(stream, tailStart, tailSize);
        for (int at = tailSize - Size; at >= 0; at--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(at)) != Signature) continue;
            long end = tailStart + at;
            ulong count = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(at + 10));
            ulong size = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(at + 12));
            ulong offset = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(at + 16));
            if (at >= Zip64Layout.LocatorSize && BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(at - Zip64Layout.LocatorSize)) == Zip64Layout.LocatorSignature)
            {
                ulong recordOffset = BinaryPrimitives.ReadUInt64LittleEndian(tail.AsSpan(at - Zip64Layout.LocatorSize + Zip64Layout.LocatorRecordField));
                if (length < Zip64Layout.RecordSize || recordOffset > (ulong)(length - Zip64Layout.RecordSize)) return Result<ZipEnd>.Fail("zip64 directory is out of range");
                var record = ReadAt(stream, (long)recordOffset, Zip64Layout.RecordSize);
                if (!Zip64Layout.IsRecord(record)) return Result<ZipEnd>.Fail("zip64 directory is damaged");
                count = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(32));
                size = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(40));
                offset = BinaryPrimitives.ReadUInt64LittleEndian(record.AsSpan(Zip64Layout.RecordOffsetField));
                if (count > int.MaxValue || size > (ulong)end || offset > (ulong)end || offset + size > (ulong)end) return Result<ZipEnd>.Fail("zip directory is out of range");
                return Result<ZipEnd>.Ok(new ZipEnd((long)offset, (long)size, end, (int)count) { OffsetField = (long)recordOffset + Zip64Layout.RecordOffsetField, OffsetWidth = 8 });
            }
            if (count == Zip64Layout.Sentinel16 || size == Zip64Layout.Sentinel32 || offset == Zip64Layout.Sentinel32) return Result<ZipEnd>.Fail("zip64 directory is missing its locator");
            if (offset + size > (ulong)end) return Result<ZipEnd>.Fail("zip directory is out of range");
            return Result<ZipEnd>.Ok(new ZipEnd((long)offset, (long)size, end, (int)count) { OffsetField = end + 16, OffsetWidth = 4 });
        }
        return Result<ZipEnd>.Fail("file has no zip directory");
    }

    private static byte[] ReadAt(Stream stream, long offset, int count)
    {
        var bytes = new byte[count];
        stream.Position = offset;
        stream.ReadExactly(bytes);
        return bytes;
    }
}
