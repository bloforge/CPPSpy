using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Assets;

public static class AudioWaveform
{
    private const ushort PcmTag = 1;
    private const ushort FloatTag = 3;
    public const int MaxBuckets = 4096;

    public static Result<float[]> FromWave(byte[] wav, int buckets)
    {
        if (buckets is < 1 or > MaxBuckets) return Result<float[]>.Fail("waveform bucket count is out of range");
        if (wav.Length < 12 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF" || Encoding.ASCII.GetString(wav, 8, 4) != "WAVE")
            return Result<float[]>.Fail("waveform input is not a wav file");
        ushort format = 0, channels = 0, bits = 0;
        int dataStart = -1, dataLength = 0;
        long position = 12;
        while (position + 8 <= wav.Length)
        {
            string id = Encoding.ASCII.GetString(wav, (int)position, 4);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan((int)position + 4));
            long body = position + 8;
            if (size > wav.Length - body) return Result<float[]>.Fail("wav chunk runs past the end of the file");
            if (id == "fmt " && size >= 16)
            {
                format = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan((int)body));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan((int)body + 2));
                bits = BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan((int)body + 14));
            }
            else if (id == "data")
            {
                dataStart = (int)body;
                dataLength = (int)size;
                break;
            }
            position = body + size + (size & 1);
        }
        if (dataStart < 0) return Result<float[]>.Fail("wav file has no data chunk");
        if (channels == 0) return Result<float[]>.Fail("wav file has no format chunk");
        bool isFloat = format == FloatTag;
        if (format != PcmTag && !isFloat) return Result<float[]>.Fail("waveform needs pcm or float samples");
        if (isFloat ? bits != 32 : bits is not (8 or 16 or 24 or 32))
            return Result<float[]>.Fail("wav sample width is not supported");
        int width = bits / 8;
        int frameSize = channels * width;
        int frames = dataLength / frameSize;
        var peaks = new float[buckets];
        if (frames == 0) return Result<float[]>.Ok(peaks);
        for (int frame = 0; frame < frames; frame++)
        {
            int bucket = (int)((long)frame * buckets / frames);
            int at = dataStart + frame * frameSize;
            for (int channel = 0; channel < channels; channel++)
            {
                float value = SampleMagnitude(wav, at + channel * width, bits, isFloat);
                if (value > peaks[bucket]) peaks[bucket] = value;
            }
        }
        return Result<float[]>.Ok(peaks);
    }

    private static float SampleMagnitude(byte[] wav, int at, int bits, bool isFloat)
    {
        if (isFloat)
        {
            float value = BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(at)));
            return float.IsNaN(value) ? 0 : Math.Min(Math.Abs(value), 1f);
        }
        return bits switch
        {
            8 => Math.Abs(wav[at] - 128) / 128f,
            16 => Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(at))) / 32768f,
            24 => Math.Abs(Int24(wav, at)) / 8388608f,
            _ => Math.Min(Math.Abs((float)BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(at))) / 2147483648f, 1f),
        };
    }

    private static int Int24(byte[] wav, int at)
    {
        int value = wav[at] | (wav[at + 1] << 8) | (wav[at + 2] << 16);
        return (value & 0x800000) != 0 ? value - 0x1000000 : value;
    }
}
