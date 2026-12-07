using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Assets;

public static class WaveWriter
{
    private const int HeaderSize = 44;
    private const ushort PcmTag = 1;
    private const ushort FloatTag = 3;

    public static Result<byte[]> Write(int channels, int frequency, int bitsPerSample, bool isFloat, ReadOnlySpan<byte> data)
    {
        if (channels <= 0 || channels > ushort.MaxValue) return Result<byte[]>.Fail("wav channel count is out of range");
        if (frequency <= 0) return Result<byte[]>.Fail("wav frequency is out of range");
        if (bitsPerSample is not (8 or 16 or 24 or 32)) return Result<byte[]>.Fail("wav sample width is not supported");
        if (isFloat && bitsPerSample != 32) return Result<byte[]>.Fail("wav float samples must be 32 bits");
        int blockAlign = channels * bitsPerSample / 8;
        int length = data.Length - data.Length % blockAlign;
        int padded = length + (length & 1);
        var bytes = new byte[HeaderSize + padded];
        var span = bytes.AsSpan();
        Encoding.ASCII.GetBytes("RIFF").CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)(36 + padded));
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(span[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(span[20..], isFloat ? FloatTag : PcmTag);
        BinaryPrimitives.WriteUInt16LittleEndian(span[22..], (ushort)channels);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)frequency);
        BinaryPrimitives.WriteUInt32LittleEndian(span[28..], (uint)(frequency * blockAlign));
        BinaryPrimitives.WriteUInt16LittleEndian(span[32..], (ushort)blockAlign);
        BinaryPrimitives.WriteUInt16LittleEndian(span[34..], (ushort)bitsPerSample);
        Encoding.ASCII.GetBytes("data").CopyTo(span[36..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[40..], (uint)length);
        data[..length].CopyTo(span[HeaderSize..]);
        return Result<byte[]>.Ok(bytes);
    }
}
