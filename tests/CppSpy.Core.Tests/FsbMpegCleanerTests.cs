using CppSpy.Core.Assets;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class FsbMpegCleanerTests
{
    private static byte[] MpegFrame()
    {
        var frame = new byte[417];
        frame[0] = 0xff;
        frame[1] = 0xfb;
        frame[2] = 0x90;
        frame[3] = 0x00;
        for (int i = 4; i < frame.Length; i++) frame[i] = 0x11;
        return frame;
    }

    [Fact]
    public void MpegPaddingAfterEachFrameIsRemoved()
    {
        byte[] frame = MpegFrame();
        var input = new List<byte>();
        for (int copy = 0; copy < 2; copy++)
        {
            input.AddRange(frame);
            input.AddRange([0xaa, 0xaa, 0xaa]);
        }
        var cleaned = FsbMpegCleaner.Clean(input.ToArray(), 1);
        Assert.True(cleaned.IsOk, cleaned.Error);
        Assert.Equal(frame.Concat(frame).ToArray(), cleaned.Value);
    }

    [Fact]
    public void MpegWithoutSyncIsRefused()
    {
        var data = MpegFrame();
        data[0] = 0x00;
        var result = FsbMpegCleaner.Clean(data, 1);
        Assert.False(result.IsOk);
        Assert.Equal("mpeg frame sync is missing at 0x0", result.Error);
    }

    [Fact]
    public void MpegLayerTwoIsRefused()
    {
        var data = MpegFrame();
        data[1] = 0xfd;
        var result = FsbMpegCleaner.Clean(data, 1);
        Assert.False(result.IsOk);
        Assert.Equal("only mpeg layer 3 is supported in fsb", result.Error);
    }

    [Fact]
    public void MpegMultichannelIsRefused()
    {
        Assert.False(FsbMpegCleaner.Clean(MpegFrame(), 3).IsOk);
    }
}
