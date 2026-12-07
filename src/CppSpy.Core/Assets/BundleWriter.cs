using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Assets;

public static class BundleWriter
{
    private const uint InfoAndDirectoryCombined = 0x40;
    private const int BlockAlign = 16;
    private const int FormatAlignedFrom = 7;

    public static Result<byte[]> Replace(UnityBundle bundle, IReadOnlyDictionary<int, byte[]> replacements)
    {
        if (replacements.Keys.Any(index => (uint)index >= (uint)bundle.Entries.Count))
            return Result<byte[]>.Fail("bundle entry index is out of range");

        var contents = new List<byte[]>(bundle.Entries.Count);
        for (int index = 0; index < bundle.Entries.Count; index++)
        {
            if (replacements.TryGetValue(index, out var replacement))
            {
                contents.Add(replacement);
                continue;
            }
            var read = bundle.Read(index);
            if (!read.IsOk) return Result<byte[]>.Fail(read.Error!);
            contents.Add(read.Value!);
        }

        long dataSize = contents.Sum(content => (long)content.Length);
        if (dataSize > Array.MaxLength - 1024 * 1024) return Result<byte[]>.Fail("bundle is too large to write");

        var info = BlockInfo(bundle.Entries, contents, dataSize);
        var output = new List<byte>();
        output.AddRange("UnityFS\0"u8.ToArray());
        PutBigEndian(output, bundle.FormatVersion, 4);
        AddString(output, bundle.PlayerVersion);
        AddString(output, bundle.EngineVersion);
        int totalSizeAt = output.Count;
        PutBigEndian(output, 0, 8);
        PutBigEndian(output, info.Length, 4);
        PutBigEndian(output, info.Length, 4);
        PutBigEndian(output, InfoAndDirectoryCombined, 4);
        if (bundle.FormatVersion >= FormatAlignedFrom)
            while (output.Count % BlockAlign != 0) output.Add(0);
        output.AddRange(info);
        foreach (var content in contents) output.AddRange(content);
        PutBigEndian(output, output.Count, 8, totalSizeAt);
        return Result<byte[]>.Ok(output.ToArray());
    }

    private static byte[] BlockInfo(IReadOnlyList<BundleEntry> entries, List<byte[]> contents, long dataSize)
    {
        var info = new List<byte>();
        info.AddRange(new byte[16]);
        PutBigEndian(info, 1, 4);
        PutBigEndian(info, dataSize, 4);
        PutBigEndian(info, dataSize, 4);
        PutBigEndian(info, 0, 2);
        PutBigEndian(info, entries.Count, 4);
        long offset = 0;
        for (int index = 0; index < entries.Count; index++)
        {
            PutBigEndian(info, offset, 8);
            PutBigEndian(info, contents[index].Length, 8);
            PutBigEndian(info, entries[index].Flags, 4);
            AddString(info, entries[index].Name);
            offset += contents[index].Length;
        }
        return info.ToArray();
    }

    private static void AddString(List<byte> bytes, string text)
    {
        bytes.AddRange(Encoding.UTF8.GetBytes(text));
        bytes.Add(0);
    }

    private static void PutBigEndian(List<byte> bytes, long value, int width, int at = -1)
    {
        Span<byte> field = stackalloc byte[8];
        switch (width)
        {
            case 2: BinaryPrimitives.WriteUInt16BigEndian(field, (ushort)value); break;
            case 4: BinaryPrimitives.WriteUInt32BigEndian(field, (uint)value); break;
            default: BinaryPrimitives.WriteInt64BigEndian(field, value); break;
        }
        var slice = field[..width];
        if (at < 0)
        {
            foreach (byte item in slice) bytes.Add(item);
            return;
        }
        for (int i = 0; i < width; i++) bytes[at + i] = slice[i];
    }
}
