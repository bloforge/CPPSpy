using System.Buffers.Binary;

namespace CppSpy.Core.Scripting.Apk;

internal sealed record ZipEnd(long CdOffset, long CdSize, long EndOffset, int Count)
{
    private const uint Signature = 0x06054B50;
    private const int Size = 22;
    private const int MaxTail = Size + 65535;

    public static Result<ZipEnd> Read(Stream stream)
    {
        long length = stream.Length;
        if (length < Size) return Result<ZipEnd>.Fail("file is too small to be a package");
        int tailSize = (int)Math.Min(length, MaxTail);
        long tailStart = length - tailSize;
        var tail = new byte[tailSize];
        stream.Position = tailStart;
        stream.ReadExactly(tail);
        for (int at = tailSize - Size; at >= 0; at--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(at)) != Signature) continue;
            int count = BinaryPrimitives.ReadUInt16LittleEndian(tail.AsSpan(at + 10));
            long size = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(at + 12));
            long offset = BinaryPrimitives.ReadUInt32LittleEndian(tail.AsSpan(at + 16));
            long end = tailStart + at;
            if (count == ushort.MaxValue || size == uint.MaxValue || offset == uint.MaxValue) return Result<ZipEnd>.Fail("zip64 packages are not supported");
            if (offset + size > end) return Result<ZipEnd>.Fail("zip directory is out of range");
            return Result<ZipEnd>.Ok(new ZipEnd(offset, size, end, count));
        }
        return Result<ZipEnd>.Fail("file has no zip directory");
    }
}
