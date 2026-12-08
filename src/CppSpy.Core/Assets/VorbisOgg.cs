namespace CppSpy.Core.Assets;

public static class VorbisOgg
{
    private const int ReadAllChunk = 1 << 16;

    public static Result<VorbisChunkReader> Open(byte[] oggFile)
    {
        var stream = VorbisOggReader.Read(oggFile);
        if (!stream.IsOk) return Result<VorbisChunkReader>.Fail(stream.Error!);
        var packets = stream.Value!.Packets;
        if (packets.Count < 3) return Result<VorbisChunkReader>.Fail("ogg stream has no vorbis headers");
        var identification = VorbisIdentification.Parse(packets[0]);
        if (!identification.IsOk) return Result<VorbisChunkReader>.Fail(identification.Error!);
        var setup = VorbisSetup.Parse(packets[2], identification.Value!.Channels);
        if (!setup.IsOk) return Result<VorbisChunkReader>.Fail(setup.Error!);
        var decoder = new VorbisStreamDecoder(identification.Value!, setup.Value!);
        var audio = packets.GetRange(3, packets.Count - 3);
        return Result<VorbisChunkReader>.Ok(new VorbisChunkReader(decoder, identification.Value!.Channels, identification.Value.SampleRate, audio, stream.Value.LastGranule));
    }

    public static Result<VorbisPcm> Decode(byte[] oggFile)
    {
        var reader = Open(oggFile);
        if (!reader.IsOk) return Result<VorbisPcm>.Fail(reader.Error!);
        var chunks = new List<float[][]>();
        int frames = 0;
        while (true)
        {
            var chunk = reader.Value!.ReadChunk(ReadAllChunk);
            if (!chunk.IsOk) return Result<VorbisPcm>.Fail(chunk.Error!);
            if (chunk.Value is not { } pcm) break;
            chunks.Add(pcm.Samples);
            frames += pcm.Samples[0].Length;
        }
        int channels = reader.Value!.Channels;
        var samples = new float[channels][];
        for (int ch = 0; ch < channels; ch++)
        {
            samples[ch] = new float[frames];
            int offset = 0;
            foreach (var chunk in chunks)
            {
                Array.Copy(chunk[ch], 0, samples[ch], offset, chunk[ch].Length);
                offset += chunk[ch].Length;
            }
        }
        return Result<VorbisPcm>.Ok(new VorbisPcm(channels, reader.Value.SampleRate, samples));
    }

    public static Result<VorbisPeaks> Peaks(byte[] oggFile, int framesPerBucket)
    {
        if (framesPerBucket < 1) return Result<VorbisPeaks>.Fail("bucket size must be at least one frame");
        var reader = Open(oggFile);
        if (!reader.IsOk) return Result<VorbisPeaks>.Fail(reader.Error!);
        int channels = reader.Value!.Channels;
        var minimum = new List<float>();
        var maximum = new List<float>();
        long frames = 0;
        while (true)
        {
            var chunk = reader.Value.ReadChunk(framesPerBucket);
            if (!chunk.IsOk) return Result<VorbisPeaks>.Fail(chunk.Error!);
            if (chunk.Value is not { } pcm) break;
            for (int ch = 0; ch < channels; ch++)
            {
                float low = float.MaxValue;
                float high = float.MinValue;
                foreach (float sample in pcm.Samples[ch])
                {
                    if (sample < low) low = sample;
                    if (sample > high) high = sample;
                }
                minimum.Add(low);
                maximum.Add(high);
            }
            frames += pcm.Samples[0].Length;
        }
        return Result<VorbisPeaks>.Ok(new VorbisPeaks(channels, reader.Value.SampleRate, frames, framesPerBucket, minimum.ToArray(), maximum.ToArray()));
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
}
