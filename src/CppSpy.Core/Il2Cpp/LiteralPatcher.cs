using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Il2Cpp;

public static class LiteralPatcher
{
    public static Result<byte[]> Apply(byte[] metadata, IReadOnlyDictionary<int, string> edits)
    {
        if (metadata.Length < 24 || BinaryPrimitives.ReadUInt32LittleEndian(metadata) == MetadataParser.Sanity) return ApplyPlain(metadata, edits);
        var decrypted = MetadataDecryptor.Decrypt(metadata);
        if (!decrypted.IsOk) return ApplyPlain(metadata, edits);
        var (plain, key) = decrypted.Value!;
        var patched = ApplyPlain(plain, edits);
        return patched.IsOk ? Result<byte[]>.Ok(MetadataDecryptor.Apply(patched.Value!, key)) : patched;
    }

    private static Result<byte[]> ApplyPlain(byte[] metadata, IReadOnlyDictionary<int, string> edits)
    {
        if (metadata.Length < 24) return Result<byte[]>.Fail("metadata file is too small");
        int version = BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(4));
        int tableOffset = BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(8));
        int tableSize = BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(12));
        int dataHeader = version >= 38 ? 20 : 16;
        int dataOffset = BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(dataHeader));
        int dataSize = BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(dataHeader + 4));
        if (tableOffset < 0 || tableSize < 0 || (long)tableOffset + tableSize > metadata.Length || dataOffset < 0 || dataSize < 0 || (long)dataOffset + dataSize > metadata.Length)
            return Result<byte[]>.Fail("string literal table lies outside the metadata file");
        if (edits.Count == 0) return Result<byte[]>.Ok((byte[])metadata.Clone());
        return version >= 35
            ? ApplyOffsetTable(metadata, edits, tableOffset, tableSize, dataHeader, dataOffset, dataSize)
            : ApplyLengthTable(metadata, edits, tableOffset, tableSize, dataOffset);
    }

    private static Result<byte[]> ApplyLengthTable(byte[] metadata, IReadOnlyDictionary<int, string> edits, int tableOffset, int tableSize, int dataOffset)
    {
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

    private static Result<byte[]> ApplyOffsetTable(byte[] metadata, IReadOnlyDictionary<int, string> edits, int tableOffset, int tableSize, int dataHeader, int dataOffset, int dataSize)
    {
        int entries = tableSize / 4;
        var indices = Enumerable.Range(0, entries).Select(i => BinaryPrimitives.ReadInt32LittleEndian(metadata.AsSpan(tableOffset + i * 4))).ToArray();
        var lengths = StringLiteralLengths.WithLengths(indices, dataSize);
        int count = lengths.Length;
        if (edits.Keys.Any(index => index < 0 || index >= count)) return Result<byte[]>.Fail($"string literal #{edits.Keys.Where(index => index < 0 || index >= count).Min()} does not exist");
        var texts = new byte[count][];
        for (int i = 0; i < count; i++)
        {
            if (edits.TryGetValue(i, out var text)) texts[i] = Encoding.UTF8.GetBytes(text);
            else
            {
                var literal = lengths[i];
                long start = (long)dataOffset + literal.DataIndex;
                texts[i] = literal.Length == 0 || start < 0 || start + literal.Length > metadata.Length ? Array.Empty<byte>() : metadata.AsSpan((int)start, (int)literal.Length).ToArray();
            }
        }

        int sectionOffset = (metadata.Length + 3) & ~3;
        long total = texts.Sum(text => (long)text.Length);
        if (sectionOffset + total > int.MaxValue) return Result<byte[]>.Fail("metadata file is too large to extend");
        var output = new byte[sectionOffset + total];
        metadata.CopyTo(output, 0);
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(dataHeader), sectionOffset);
        BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(dataHeader + 4), (int)total);

        int cursor = 0;
        for (int i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(tableOffset + i * 4), cursor);
            texts[i].CopyTo(output, sectionOffset + cursor);
            cursor += texts[i].Length;
        }
        if (entries > count) BinaryPrimitives.WriteInt32LittleEndian(output.AsSpan(tableOffset + count * 4), cursor);
        return Result<byte[]>.Ok(output);
    }
}
