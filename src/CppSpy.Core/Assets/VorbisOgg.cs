namespace CppSpy.Core.Assets;

public static class VorbisOgg
{
    public static Result<VorbisPcm> Decode(byte[] oggFile)
    {
        var stream = VorbisOggReader.Read(oggFile);
        if (!stream.IsOk) return Result<VorbisPcm>.Fail(stream.Error!);
        var packets = stream.Value!.Packets;
        if (packets.Count < 3) return Result<VorbisPcm>.Fail("ogg stream has no vorbis headers");
        var pcm = VorbisDecoder.Decode(packets[0], packets[2], packets.GetRange(3, packets.Count - 3));
        if (!pcm.IsOk) return pcm;
        return Result<VorbisPcm>.Ok(Trim(pcm.Value!, stream.Value.LastGranule));
    }

    public static Result<byte[]> DecodeToWav(byte[] oggFile)
    {
        var pcm = Decode(oggFile);
        if (!pcm.IsOk) return Result<byte[]>.Fail(pcm.Error!);
        var value = pcm.Value!;
        int frames = value.Samples.Length == 0 ? 0 : value.Samples[0].Length;
        var data = new byte[frames * value.Channels * 2];
        int offset = 0;
        for (int frame = 0; frame < frames; frame++)
        {
            for (int ch = 0; ch < value.Channels; ch++)
            {
                short sample = ToPcm16(value.Samples[ch][frame]);
                data[offset++] = (byte)sample;
                data[offset++] = (byte)(sample >> 8);
            }
        }
        return WaveWriter.Write(value.Channels, value.SampleRate, 16, false, data);
    }

    internal static short ToPcm16(float value) =>
        (short)Math.Round(Math.Clamp(value, -1f, 1f) * 32767f, MidpointRounding.AwayFromZero);

    private static VorbisPcm Trim(VorbisPcm pcm, long granule)
    {
        if (granule < 0 || pcm.Samples.Length == 0) return pcm;
        int frames = pcm.Samples[0].Length;
        if (granule >= frames) return pcm;
        var trimmed = pcm.Samples.Select(channel => channel[..(int)granule]).ToArray();
        return pcm with { Samples = trimmed };
    }
}
