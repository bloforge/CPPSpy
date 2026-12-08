using CppSpy.Core.Assets;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class AdpcmImaTests
{
    private const int WavHeader = 44;

    private static short Sample(byte[] wav, int index) => BitConverter.ToInt16(wav, WavHeader + index * 2);

    [Fact]
    public void ImaMonoHeaderAndNibblesFollowTheStepTables()
    {
        var frame = new byte[0x24];
        frame[0] = 0xe8;
        frame[1] = 0x03;
        frame[4] = 0x07;
        var wav = AdpcmImaDecoder.DecodeToWav(frame, 1, 22050, 64);
        Assert.True(wav.IsOk, wav.Error);
        Assert.Equal(WavHeader + 64 * 2, wav.Value!.Length);
        Assert.Equal(new short[] { 1000, 1011, 1013, 1014, 1015, 1016 }, Enumerable.Range(0, 6).Select(i => Sample(wav.Value, i)).ToArray());
    }

    [Fact]
    public void ImaStereoReadsEachChannelFromItsOwnLane()
    {
        var frame = new byte[0x48];
        frame[0] = 0xe8;
        frame[1] = 0x03;
        frame[4] = 0xd0;
        frame[5] = 0x07;
        var wav = AdpcmImaDecoder.DecodeToWav(frame, 2, 44100, 64);
        Assert.True(wav.IsOk, wav.Error);
        for (int i = 0; i < 64; i++)
        {
            Assert.Equal(1000, Sample(wav.Value!, i * 2));
            Assert.Equal(2000, Sample(wav.Value!, i * 2 + 1));
        }
    }

    [Fact]
    public void ImaThreeChannelsUseTheInterleavedHeaderLayout()
    {
        var frame = new byte[0x24 * 3];
        frame[0] = 10;
        frame[2] = 20;
        frame[4] = 30;
        var wav = AdpcmImaDecoder.DecodeToWav(frame, 3, 48000, 64);
        Assert.True(wav.IsOk, wav.Error);
        for (int i = 0; i < 64; i++)
        {
            Assert.Equal(10, Sample(wav.Value!, i * 3));
            Assert.Equal(20, Sample(wav.Value!, i * 3 + 1));
            Assert.Equal(30, Sample(wav.Value!, i * 3 + 2));
        }
    }

    [Fact]
    public void ImaRefusesEmptyInput()
    {
        Assert.False(AdpcmImaDecoder.DecodeToWav([], 1, 22050, 64).IsOk);
    }
}
