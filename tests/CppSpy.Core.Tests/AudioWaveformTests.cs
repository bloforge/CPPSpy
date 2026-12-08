using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class AudioWaveformTests
{
    private static byte[] Wave(ushort format, ushort channels, ushort bits, byte[] data, uint declaredDataSize)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Encoding.ASCII.GetBytes("RIFF"));
        bytes.AddRange(new byte[4]);
        bytes.AddRange(Encoding.ASCII.GetBytes("WAVE"));
        bytes.AddRange(Encoding.ASCII.GetBytes("fmt "));
        bytes.AddRange(new byte[] { 16, 0, 0, 0 });
        bytes.AddRange(Le16(format));
        bytes.AddRange(Le16(channels));
        bytes.AddRange(new byte[] { 0x44, 0xAC, 0, 0, 0, 0, 0, 0 });
        bytes.AddRange(Le16((ushort)(channels * bits / 8)));
        bytes.AddRange(Le16(bits));
        bytes.AddRange(Encoding.ASCII.GetBytes("data"));
        bytes.AddRange(BitConverter.GetBytes(declaredDataSize));
        bytes.AddRange(data);
        var array = bytes.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(array.AsSpan(4), (uint)(array.Length - 8));
        return array;
    }

    private static byte[] Le16(ushort value)
    {
        var bytes = new byte[2];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, value);
        return bytes;
    }

    private static byte[] Samples16(params short[] values)
    {
        var bytes = new byte[values.Length * 2];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * 2), values[i]);
        return bytes;
    }

    [Fact]
    public void SixteenBitPeaksArePerBucketAndNormalised()
    {
        var data = Samples16(0, 16384, -32768, 0);
        var wav = Wave(1, 1, 16, data, (uint)data.Length);

        var peaks = AudioWaveform.FromWave(wav, 2);

        Assert.True(peaks.IsOk, peaks.Error);
        Assert.Equal(new[] { 0.5f, 1f }, peaks.Value!);
    }

    [Fact]
    public void EightBitSilenceIsCentredOnOneTwentyEight()
    {
        byte[] data = [128, 255, 0, 128];
        var wav = Wave(1, 1, 8, data, 4);

        var peaks = AudioWaveform.FromWave(wav, 1);

        Assert.True(peaks.IsOk, peaks.Error);
        Assert.Equal(1f, peaks.Value![0]);
    }

    [Fact]
    public void StereoUsesTheLoudestChannel()
    {
        var data = Samples16(100, -8192, 0, 0);
        var wav = Wave(1, 2, 16, data, (uint)data.Length);

        var peaks = AudioWaveform.FromWave(wav, 1);

        Assert.True(peaks.IsOk, peaks.Error);
        Assert.Equal(0.25f, peaks.Value![0]);
    }

    [Fact]
    public void FloatSamplesAreTakenByMagnitude()
    {
        var data = new byte[8];
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(0), 0.25f);
        BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(4), -0.75f);
        var wav = Wave(3, 1, 32, data, 8);

        var peaks = AudioWaveform.FromWave(wav, 1);

        Assert.True(peaks.IsOk, peaks.Error);
        Assert.Equal(0.75f, peaks.Value![0]);
    }

    [Fact]
    public void DataLengthPastTheFileIsRefused()
    {
        var wav = Wave(1, 1, 16, Samples16(1, 2), 400);

        var peaks = AudioWaveform.FromWave(wav, 1);

        Assert.False(peaks.IsOk);
    }

    [Fact]
    public void UnsupportedSampleWidthIsRefused()
    {
        var wav = Wave(1, 1, 12, [0, 0], 2);

        Assert.False(AudioWaveform.FromWave(wav, 1).IsOk);
    }

    [Fact]
    public void BucketCountOutsideTheLimitIsRefused()
    {
        var wav = Wave(1, 1, 16, Samples16(1), 2);

        Assert.False(AudioWaveform.FromWave(wav, 0).IsOk);
        Assert.False(AudioWaveform.FromWave(wav, AudioWaveform.MaxBuckets + 1).IsOk);
    }

    [Fact]
    public void NonWaveInputIsRefused()
    {
        Assert.False(AudioWaveform.FromWave(Encoding.ASCII.GetBytes("OggS0123456789ab"), 1).IsOk);
    }
}
