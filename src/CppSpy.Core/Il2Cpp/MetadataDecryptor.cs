using System.Buffers.Binary;

namespace CppSpy.Core.Il2Cpp;

internal static class MetadataDecryptor
{
    private const int MaxKeyLength = 8;
    private const int MinHeaderLength = 256;
    private const int HeaderWindow = 4096;
    private static readonly byte[] Magic = { 0xAF, 0x1B, 0xB1, 0xFA };

    public static Result<(byte[] Data, byte[] Key)> Decrypt(byte[] data)
    {
        if (data.Length < MinHeaderLength) return Result<(byte[], byte[])>.Fail($"file is too small to be an encrypted global-metadata.dat: {data.Length} bytes");
        foreach (int version in CandidateVersions())
        {
            var plain = PlainHeader(version);
            for (int length = 1; length <= MaxKeyLength; length++)
            {
                var key = KeyFromHeader(data, plain, length);
                if (key is null || !HeaderLooksValid(data, key)) continue;
                var decrypted = Apply(data, key);
                if (MetadataParser.Parse(decrypted).IsOk) return Result<(byte[], byte[])>.Ok((decrypted, key));
            }
        }
        return Result<(byte[], byte[])>.Fail("no repeating xor key makes the header valid, so the cipher is not a plain xor");
    }

    private static IEnumerable<int> CandidateVersions()
    {
        for (int version = 24; version <= 39; version++) yield return version;
        for (int version = 104; version <= 108; version++) yield return version;
    }

    private static byte[] PlainHeader(int version)
    {
        var header = new byte[8];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), version);
        return header;
    }

    private static byte[]? KeyFromHeader(byte[] data, byte[] plain, int length)
    {
        var key = new byte[length];
        var known = new bool[length];
        for (int position = 0; position < plain.Length; position++)
        {
            int slot = position % length;
            byte value = (byte)(data[position] ^ plain[position]);
            if (!known[slot])
            {
                key[slot] = value;
                known[slot] = true;
            }
            else if (key[slot] != value)
            {
                return null;
            }
        }
        return key;
    }

    private static bool HeaderLooksValid(byte[] data, byte[] key)
    {
        int count = Math.Min(data.Length, HeaderWindow);
        var header = new byte[count];
        for (int i = 0; i < count; i++) header[i] = (byte)(data[i] ^ key[i % key.Length]);

        int firstTable = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(8));
        if (firstTable < MinHeaderLength || firstTable > count || (firstTable - 8) % 8 != 0) return false;
        for (int at = 8; at + 8 <= firstTable; at += 8)
        {
            int offset = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(at));
            int size = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(at + 4));
            if (offset < 0 || size < 0 || (long)offset + size > data.Length) return false;
        }
        return true;
    }

    internal static byte[] Apply(byte[] data, byte[] key)
    {
        var result = (byte[])data.Clone();
        for (int i = 0; i < result.Length; i++) result[i] ^= key[i % key.Length];
        return result;
    }
}
