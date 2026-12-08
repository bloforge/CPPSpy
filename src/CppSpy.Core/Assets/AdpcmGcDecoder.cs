namespace CppSpy.Core.Assets;

public static class AdpcmGcDecoder
{
    private const int FrameBytes = 8;
    private const int SamplesPerFrame = 14;
    private const int CoefficientCount = 16;

    public static Result<byte[]> DecodeToWav(byte[] data, int channels, int sampleRate, int samplesPerChannel, short[][] coefficients, bool contiguousChannels)
    {
        if (channels < 1) return Result<byte[]>.Fail("gc adpcm needs at least one channel");
        if (sampleRate < 1) return Result<byte[]>.Fail("gc adpcm sample rate is not valid");
        if (samplesPerChannel < 1) return Result<byte[]>.Fail("gc adpcm has no samples");
        if (coefficients.Length < channels || coefficients.Take(channels).Any(set => set.Length != CoefficientCount))
            return Result<byte[]>.Fail("gc adpcm coefficients are missing");

        long perChannelBytes = data.Length / channels;
        long available = contiguousChannels
            ? perChannelBytes / FrameBytes * SamplesPerFrame
            : data.Length / (FrameBytes * channels) * SamplesPerFrame;
        int count = (int)Math.Min(samplesPerChannel, available);
        if (count < 1) return Result<byte[]>.Fail("gc adpcm data is shorter than one frame");

        var pcm = new byte[(long)count * channels * 2];
        for (int channel = 0; channel < channels; channel++)
        {
            int history1 = 0;
            int history2 = 0;
            short[] coef = coefficients[channel];
            for (int sample = 0; sample < count; sample++)
            {
                int frame = sample / SamplesPerFrame;
                int index = sample % SamplesPerFrame;
                int header = data[ByteOffset(contiguousChannels, channels, perChannelBytes, channel, frame, 0)];
                int scale = 1 << (header & 0xf);
                int coefIndex = Math.Min((header >> 4) & 0xf, 7);
                int c1 = coef[coefIndex * 2];
                int c2 = coef[coefIndex * 2 + 1];
                int nibbles = data[ByteOffset(contiguousChannels, channels, perChannelBytes, channel, frame, 1 + index / 2)];
                int nibble = index % 2 == 0 ? nibbles >> 4 : nibbles & 0xf;
                int signed = nibble >= 8 ? nibble - 16 : nibble;
                int value = (signed * scale) << 11;
                value = (value + 1024 + c1 * history1 + c2 * history2) >> 11;
                value = Math.Clamp(value, short.MinValue, short.MaxValue);
                history2 = history1;
                history1 = value;
                long target = ((long)sample * channels + channel) * 2;
                pcm[target] = (byte)value;
                pcm[target + 1] = (byte)(value >> 8);
            }
        }
        return WaveWriter.Write(channels, sampleRate, 16, false, pcm);
    }

    private static long ByteOffset(bool contiguous, int channels, long perChannelBytes, int channel, int frame, int byteInFrame)
    {
        if (contiguous) return channel * perChannelBytes + (long)frame * FrameBytes + byteInFrame;
        return (long)frame * FrameBytes * channels + byteInFrame / 2 * 2 * channels + byteInFrame % 2 + 2 * channel;
    }
}
