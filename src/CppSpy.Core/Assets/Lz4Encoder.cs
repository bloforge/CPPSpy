using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

internal static class Lz4Encoder
{
    private const int MinMatch = 4;
    private const int LastLiterals = 5;
    private const int MatchStartLimit = 12;
    private const int MaxOffset = 65535;
    private const int HashBits = 16;
    private const int Nibble = 15;

    public static byte[] Compress(ReadOnlySpan<byte> input)
    {
        var output = new byte[input.Length + input.Length / 255 + 16];
        var table = new int[1 << HashBits];
        int written = 0;
        int anchor = 0;
        int position = 0;
        int limit = input.Length - MatchStartLimit;
        while (position <= limit)
        {
            uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(input[position..]);
            int slot = (int)((sequence * 2654435761u) >> (32 - HashBits));
            int candidate = table[slot] - 1;
            table[slot] = position + 1;
            if (candidate < 0 || position - candidate > MaxOffset || BinaryPrimitives.ReadUInt32LittleEndian(input[candidate..]) != sequence)
            {
                position++;
                continue;
            }
            int matchEnd = input.Length - LastLiterals;
            int length = MinMatch;
            while (position + length < matchEnd && input[candidate + length] == input[position + length]) length++;
            written = WriteSequence(output, written, input[anchor..position], position - candidate, length);
            position += length;
            anchor = position;
        }
        written = WriteSequence(output, written, input[anchor..], 0, 0);
        return output[..written];
    }

    private static int WriteSequence(byte[] output, int at, ReadOnlySpan<byte> literals, int offset, int matchLength)
    {
        bool hasMatch = matchLength > 0;
        int matchCode = hasMatch ? matchLength - MinMatch : 0;
        output[at++] = (byte)(Math.Min(literals.Length, Nibble) << 4 | Math.Min(matchCode, Nibble));
        if (literals.Length >= Nibble) at = WriteLength(output, at, literals.Length - Nibble);
        literals.CopyTo(output.AsSpan(at));
        at += literals.Length;
        if (!hasMatch) return at;
        output[at++] = (byte)offset;
        output[at++] = (byte)(offset >> 8);
        if (matchCode >= Nibble) at = WriteLength(output, at, matchCode - Nibble);
        return at;
    }

    private static int WriteLength(byte[] output, int at, int remainder)
    {
        while (remainder >= 255)
        {
            output[at++] = 255;
            remainder -= 255;
        }
        output[at++] = (byte)remainder;
        return at;
    }
}
