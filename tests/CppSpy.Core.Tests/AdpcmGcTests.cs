using CppSpy.Core.Assets;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class AdpcmGcTests
{
    private const int WavHeader = 44;

    private static short Sample(byte[] wav, int index) => BitConverter.ToInt16(wav, WavHeader + index * 2);

    [Fact]
    public void GcDspNibblesWithZeroCoefficientsAreTheSignedValues()
    {
        var frame = new byte[8];
        frame[1] = 0x12;
        frame[2] = 0xf0;
        var coefficients = new short[1][] { new short[16] };
        var wav = AdpcmGcDecoder.DecodeToWav(frame, 1, 8000, 4, coefficients, true);
        Assert.True(wav.IsOk, wav.Error);
        Assert.Equal(new short[] { 1, 2, -1, 0 }, Enumerable.Range(0, 4).Select(i => Sample(wav.Value!, i)).ToArray());
    }

    [Fact]
    public void GcDspFeedsBackTheTwoPreviousSamples()
    {
        var frame = new byte[8];
        frame[1] = 0x12;
        frame[2] = 0xf0;
        var coefficients = new short[1][] { [2048, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] };
        var wav = AdpcmGcDecoder.DecodeToWav(frame, 1, 8000, 4, coefficients, true);
        Assert.True(wav.IsOk, wav.Error);
        Assert.Equal(new short[] { 1, 3, 2, 2 }, Enumerable.Range(0, 4).Select(i => Sample(wav.Value!, i)).ToArray());
    }

    [Fact]
    public void GcDspInterleavedChannelsUseTwoByteSubintervals()
    {
        var data = new byte[16];
        data[3] = 0x30;
        var coefficients = new short[2][] { new short[16], new short[16] };
        var wav = AdpcmGcDecoder.DecodeToWav(data, 2, 8000, 1, coefficients, false);
        Assert.True(wav.IsOk, wav.Error);
        Assert.Equal(0, Sample(wav.Value!, 0));
        Assert.Equal(3, Sample(wav.Value!, 1));
    }

    [Fact]
    public void GcDspRefusesMissingCoefficients()
    {
        var result = AdpcmGcDecoder.DecodeToWav(new byte[8], 2, 8000, 4, [new short[16]], true);
        Assert.False(result.IsOk);
    }
}
