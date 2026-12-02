using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Il2Cpp;

public static class LiteralPatcher
{
    public static Result<byte[]> Apply(byte[] metadata, IReadOnlyDictionary<int, string> edits)
    {
        if (metadata.Length < 24) return Result<byte[]>.Fail("metadata file is too small");
        int tableOffset = BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(8));
        int tableSize = BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(12));
        int dataOffset = BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(16));
        if (tableOffset < 0 || tableSize < 0 || (long)tableOffset + tableSize > metadata.Length || dataOffset < 0 || dataOffset > metadata.Length)
            return Result<byte[]>.Fail("string literal table lies outside the metadata file");

        var tail = new List<byte>();
        var output = (byte[])metadata.Clone();
        foreach (var (index, text) in edits.OrderBy(edit => edit.Key))
        {
            long entry = tableOffset + (long)index * 8;
            if (index < 0 || entry + 8 > tableOffset + tableSize) return Result<byte[]>.Fail($"string literal #{index} does not exist");
            var bytes = Encoding.UTF8.GetBytes(text);
            long dataIndex = (long)metadata.Length + tail.Count - dataOffset;
            if (dataIndex > int.MaxValue) return Result<byte[]>.Fail("metadata file is too large to extend");
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan((int)entry), (uint)bytes.Length);
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan((int)entry + 4), (int)dataIndex);
            tail.AddRange(bytes);
        }
        return Result<byte[]>.Ok(tail.Count == 0 ? output : output.Concat(tail).ToArray());
    }
}
