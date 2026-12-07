using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

public static class SerializedFileWriter
{
    private const int Align = 8;

    public static Result<byte[]> Replace(byte[] file, IReadOnlyDictionary<long, byte[]> replacements)
    {
        if (replacements.Count == 0) return Result<byte[]>.Ok(file.ToArray());
        var opened = SerializedFile.Open(file);
        if (!opened.IsOk) return Result<byte[]>.Fail(opened.Error!);
        var serialized = opened.Value!;
        foreach (long pathId in replacements.Keys)
            if (!serialized.Objects.Any(obj => obj.PathId == pathId))
                return Result<byte[]>.Fail($"object {pathId} is not in this file");

        bool big = serialized.BigEndian;
        bool wide = serialized.Version >= 22;
        long dataOffset = ReadDataOffset(file, wide);
        int stride = wide ? 24 : 20;
        var placements = new List<(int Index, long Position, byte[] Bytes)>();
        long end = file.Length;
        for (int i = 0; i < serialized.Objects.Count; i++)
        {
            var obj = serialized.Objects[i];
            if (!replacements.TryGetValue(obj.PathId, out var bytes)) continue;
            long position = obj.Size >= bytes.Length ? obj.Offset : AlignUp(end);
            if (position != obj.Offset) end = position + bytes.Length;
            placements.Add((i, position, bytes));
        }

        var result = new byte[end];
        file.CopyTo(result, 0);
        foreach (var (index, position, bytes) in placements)
        {
            long relative = position - dataOffset;
            if (relative < 0 || (!wide && relative > uint.MaxValue)) return Result<byte[]>.Fail("object data does not fit the file layout");
            if (!wide && bytes.Length > uint.MaxValue) return Result<byte[]>.Fail("object is too large for this file version");
            bytes.CopyTo(result, position);
            long entry = serialized.ObjectTableOffset + (long)index * stride;
            long offsetField = entry + 8;
            long sizeField = offsetField + (wide ? 8 : 4);
            WriteField(result, offsetField, relative, wide ? 8 : 4, big);
            WriteField(result, sizeField, bytes.Length, 4, big);
        }

        if (end <= uint.MaxValue) WriteField(result, 4, end, 4, big: true);
        else if (!wide) return Result<byte[]>.Fail("file is too large for this file version");
        if (wide) WriteField(result, 24, end, 8, big: true);
        return Result<byte[]>.Ok(result);
    }

    private static long AlignUp(long value) => (value + Align - 1) & ~(long)(Align - 1);

    private static long ReadDataOffset(byte[] file, bool wide) =>
        wide ? BinaryPrimitives.ReadInt64BigEndian(file.AsSpan(32)) : BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(12));

    private static void WriteField(byte[] buffer, long position, long value, int width, bool big)
    {
        var span = buffer.AsSpan((int)position, width);
        switch (width)
        {
            case 4 when big: BinaryPrimitives.WriteUInt32BigEndian(span, (uint)value); break;
            case 4: BinaryPrimitives.WriteUInt32LittleEndian(span, (uint)value); break;
            case 8 when big: BinaryPrimitives.WriteInt64BigEndian(span, value); break;
            default: BinaryPrimitives.WriteInt64LittleEndian(span, value); break;
        }
    }
}
