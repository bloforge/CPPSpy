using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

public sealed record Pcm16Audio(int Channels, int Frequency, byte[] Data);

public static class WavReader
{
    private const ushort PcmTag = 1;
    private const ushort FloatTag = 3;
    private const ushort ExtensibleTag = 0xFFFE;
    private const int MaxChannels = 32;

    public static Result<Pcm16Audio> ToPcm16(byte[] wav)
    {
        if (wav.Length < 12 || !wav.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !wav.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            return Result<Pcm16Audio>.Fail("file is not a RIFF WAVE file");
        int channels = 0, frequency = 0, bits = 0;
        ushort tag = 0;
        int dataAt = -1, dataSize = 0;
        long at = 12;
        while (at + 8 <= wav.Length)
        {
            var id = wav.AsSpan((int)at, 4);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan((int)at + 4));
            long body = at + 8;
            if (body + size > wav.Length) size = wav.Length - body;
            if (id.SequenceEqual("fmt "u8) && size >= 16)
            {
                var fmt = wav.AsSpan((int)body);
                tag = BinaryPrimitives.ReadUInt16LittleEndian(fmt);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt[2..]);
                frequency = (int)BinaryPrimitives.ReadUInt32LittleEndian(fmt[4..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(fmt[14..]);
                if (tag == ExtensibleTag && size >= 26) tag = BinaryPrimitives.ReadUInt16LittleEndian(fmt[24..]);
            }
            else if (id.SequenceEqual("data"u8))
            {
                dataAt = (int)body;
                dataSize = (int)size;
            }
            at = body + size + (size & 1);
        }
        if (channels is < 1 or > MaxChannels) return Result<Pcm16Audio>.Fail("wav channel count is not supported");
        if (frequency <= 0) return Result<Pcm16Audio>.Fail("wav frequency is not valid");
        if (dataAt < 0) return Result<Pcm16Audio>.Fail("wav has no data chunk");
        bool supported = (tag == PcmTag && bits is 8 or 16 or 24 or 32) || (tag == FloatTag && bits == 32);
        if (!supported) return Result<Pcm16Audio>.Fail($"wav format {tag} with {bits} bits is not supported");
        int bytesPerSample = bits / 8;
        int frames = dataSize / (channels * bytesPerSample);
        var source = wav.AsSpan(dataAt, frames * channels * bytesPerSample);
        var output = new byte[frames * channels * 2];
        for (int i = 0; i < frames * channels; i++)
        {
            short value = tag == FloatTag
                ? (short)Math.Clamp(Math.Round(BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(source[(i * 4)..])) * 32767.0), short.MinValue, short.MaxValue)
                : bits switch
                {
                    8 => (short)((source[i] - 128) << 8),
                    16 => BinaryPrimitives.ReadInt16LittleEndian(source[(i * 2)..]),
                    24 => (short)(source[i * 3 + 1] | source[i * 3 + 2] << 8),
                    _ => BinaryPrimitives.ReadInt16LittleEndian(source[(i * 4 + 2)..]),
                };
            BinaryPrimitives.WriteInt16LittleEndian(output.AsSpan(i * 2), value);
        }
        return Result<Pcm16Audio>.Ok(new Pcm16Audio(channels, frequency, output));
    }
}
