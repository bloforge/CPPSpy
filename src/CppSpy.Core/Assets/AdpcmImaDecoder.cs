namespace CppSpy.Core.Assets;

public static class AdpcmImaDecoder
{
    private const int FrameBytesPerChannel = 0x24;
    private const int SamplesPerFrame = 64;
    private const int MaxStepIndex = 88;

    private static readonly int[] StepTable =
    [
        7, 8, 9, 10, 11, 12, 13, 14, 16, 17, 19, 21, 23, 25, 28, 31, 34, 37, 41, 45,
        50, 55, 60, 66, 73, 80, 88, 97, 107, 118, 130, 143, 157, 173, 190, 209, 230, 253, 279, 307,
        337, 371, 408, 449, 494, 544, 598, 658, 724, 796, 876, 963, 1060, 1166, 1282, 1411, 1552, 1707, 1878, 2066,
        2272, 2499, 2749, 3024, 3327, 3660, 4026, 4428, 4871, 5358, 5894, 6484, 7132, 7845, 8630, 9493, 10442, 11487, 12635, 13899,
        15289, 16818, 18500, 20350, 22385, 24623, 27086, 29794, 32767,
    ];

    private static readonly int[] IndexTable = [-1, -1, -1, -1, 2, 4, 6, 8, -1, -1, -1, -1, 2, 4, 6, 8];

    public static Result<byte[]> DecodeToWav(byte[] data, int channels, int sampleRate, int samplesPerChannel)
    {
        if (channels < 1) return Result<byte[]>.Fail("ima adpcm needs at least one channel");
        if (sampleRate < 1) return Result<byte[]>.Fail("ima adpcm sample rate is not valid");
        if (samplesPerChannel < 1) return Result<byte[]>.Fail("ima adpcm has no samples");
        int frameBytes = FrameBytesPerChannel * channels;
        int frames = data.Length / frameBytes;
        long available = (long)frames * SamplesPerFrame;
        int count = (int)Math.Min(samplesPerChannel, available);
        if (count < 1) return Result<byte[]>.Fail("ima adpcm data is shorter than one frame");

        var pcm = new byte[(long)count * channels * 2];
        var samples = new short[SamplesPerFrame];
        for (int frame = 0; frame * SamplesPerFrame < count; frame++)
        {
            int wanted = Math.Min(SamplesPerFrame, count - frame * SamplesPerFrame);
            for (int channel = 0; channel < channels; channel++)
            {
                DecodeFrame(data, frame * frameBytes, channels, channel, samples);
                for (int i = 0; i < wanted; i++)
                {
                    long index = ((long)frame * SamplesPerFrame + i) * channels + channel;
                    short value = samples[i];
                    pcm[index * 2] = (byte)value;
                    pcm[index * 2 + 1] = (byte)(value >> 8);
                }
            }
        }
        return WaveWriter.Write(channels, sampleRate, 16, false, pcm);
    }

    private static void DecodeFrame(byte[] data, int frame, int channels, int channel, short[] output)
    {
        if (channels == 1) DecodeMono(data, frame, output);
        else if (channels == 2) DecodeStereoLane(data, frame, channel, output);
        else DecodeInterleaved(data, frame, channels, channel, output);
    }

    private static void DecodeMono(byte[] data, int frame, short[] output)
    {
        int predictor = ReadHeaderPredictor(data, frame);
        int step = ReadHeaderStep(data, frame + 2);
        output[0] = (short)predictor;
        for (int n = 0; n < SamplesPerFrame - 1; n++)
        {
            int code = (data[frame + 4 + n / 2] >> (n % 2 == 0 ? 0 : 4)) & 0xf;
            Expand(code, ref predictor, ref step);
            output[n + 1] = (short)predictor;
        }
    }

    private static void DecodeStereoLane(byte[] data, int frame, int channel, short[] output)
    {
        int lane = frame + 4 * channel;
        int predictor = ReadHeaderPredictor(data, lane);
        int step = ReadHeaderStep(data, lane + 2);
        output[0] = (short)predictor;
        for (int n = 0; n < SamplesPerFrame - 1; n++)
        {
            int offset = frame + 8 + 4 * channel + 8 * (n / 8) + (n % 8) / 2;
            int code = (data[offset] >> (n % 2 == 0 ? 0 : 4)) & 0xf;
            Expand(code, ref predictor, ref step);
            output[n + 1] = (short)predictor;
        }
    }

    private static void DecodeInterleaved(byte[] data, int frame, int channels, int channel, short[] output)
    {
        int predictor = ReadHeaderPredictor(data, frame + 2 * channel);
        int step = ReadHeaderStep(data, frame + 2 * channel + 2 * channels);
        output[0] = (short)predictor;
        for (int n = 0; n < SamplesPerFrame - 1; n++)
        {
            int offset = frame + 4 * channels + 2 * channel + (n / 4) * 2 * channels + (n % 4) / 2;
            int code = (data[offset] >> (n % 2 == 0 ? 0 : 4)) & 0xf;
            Expand(code, ref predictor, ref step);
            output[n + 1] = (short)predictor;
        }
    }

    private static int ReadHeaderPredictor(byte[] data, int offset) => (short)(data[offset] | data[offset + 1] << 8);

    private static int ReadHeaderStep(byte[] data, int offset) => Math.Clamp((int)(sbyte)data[offset], 0, MaxStepIndex);

    private static void Expand(int code, ref int predictor, ref int stepIndex)
    {
        int step = StepTable[stepIndex];
        int delta = step >> 3;
        if ((code & 1) != 0) delta += step >> 2;
        if ((code & 2) != 0) delta += step >> 1;
        if ((code & 4) != 0) delta += step;
        if ((code & 8) != 0) delta = -delta;
        predictor = Math.Clamp(predictor + delta, short.MinValue, short.MaxValue);
        stepIndex = Math.Clamp(stepIndex + IndexTable[code], 0, MaxStepIndex);
    }
}
