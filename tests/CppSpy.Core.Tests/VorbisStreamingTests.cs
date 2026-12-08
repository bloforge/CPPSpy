using CppSpy.Core.Assets;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class VorbisStreamingTests
{
    private const int FixtureFrames = 2400;
    private const int FixtureChannels = 2;
    private const int FixtureRate = 8000;

    private const string FixtureBase64 =
            "T2dnUwACAAAAAAAAAAAmMyqvAAAAABvLEiIBHgF2b3JiaXMAAAAAAkAfAAAAAAAAQGoAAAAAAACZAU9nZ1MAAAAAAAAAAAAAJjMq" +
            "rwEAAAD803wCDED/////////////XQN2b3JiaXMNAAAATGF2ZjYzLjE2LjEwMAEAAAAfAAAAZW5jb2Rlcj1MYXZjNjMuMjQuMTAw" +
            "IGxpYnZvcmJpcwEFdm9yYmlzEUJDVgEAAAEADFIUISUZU0pjCJVSUikFHWNQW0cdY9Q5RiFkEFOISRmle08qlVhKyBFSWClFHVNM" +
            "U0mVUpYpRR1jFFNIIVPWMWWhcxRLhkkJJWxNrnQWS+iZY5YxRh1jzlpKnWPWMUUdY1JSSaFzGDpmJWQUOkbF6GJ8MDqVokIovsfe" +
            "UukthYpbir3XGlPrLYQYS2nBCGFz7bXV3EpqxRhjjDHGxeJTKILQkFUAAAEAAEAEAUJDVgEACgAAwlAMRVGA0JBVAEAGAIAAFEVx" +
            "FMdxHEeSJMsCQkNWAQBAAAACAAAojuEokiNJkmRZlmVZlqZ5lqi5qi/7ri7rru3qug6EhqwEAMgAABglHnUOQmmMSBAp5qQYY4QQ" +
            "QggNgUUVc9BaCK5zUErMEFjOIOWkQmA5ZBCDjIEHFULKOQcidUopBiW4VkLGHBAaskIACM0AMEgSIGkaIGkaAAAAAAAAAEieBmie" +
            "CGieCAAAAAAAAACS5gGa6AGa6AEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAIHke4Iki4IkiAAAAAAAAAGiiCHieCYimCQAAAAAAAACaKAKeKQKiaQIAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAIHke4Iki4IkiAAAAAAAAAGiiCIimCXiiCQAAAAAA" +
            "AACaKAKiaQKe6QEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAhwAAAIsBAKDVkRAMQJADgcR5IAAMBxHMsCAADHcSwLAAAsy9I0AACwLEvTAAAA" +
            "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAEAAAMOAAABJhQBgoN" +
            "WQkARAEAGAxF0wCWBbAsgKYBNA3geQDRA5gmABAAAFDgAAAQYIOmxOIAhYasBACiAAAMiuJIluV58DxNE0V4nqaJIkTT80QRpul5" +
            "ogjV9DzThKp6nmnCdUXRNIEomqYAAIACBwCAABs0JRYHKDRkJQAQEgBgUBRJ8jzPE0XTVFVVhed5niiKommqquvC8zxPFEXRNFXV" +
            "dSGKnmeapqmqruu6EEXPM03TVFXXdV2YpiiapmmqquvKMkxTFE3TNFXVdWUZqiqKpmmaquq6sgxE0TRNU1VdV5aBKJqmqrqu68oy" +
            "EEXTVFVXdV1ZBqapqqrqurIrywDVVFXXlWVZBqiq67quLMs2QFVd13Vl2ZYBruu6sizLtg3AdWVZlm1bAADAgQMAQIARdJJRZRE2" +
            "mnDhASg0ZEUAEAUAABijlGJKGcYkhBJCxJiEUEKopJRSUikVhBJKKqWCUEJIoWRSUkqplApCKSWFUEEopZQQCgAAO3AAADuwEAoN" +
            "WQkA5AEAEIQgxBhjjEkJGWPMOecghIwx5pxzUkrGGHPOOSklY4w555yU0jnnnHNOSumcc845J6V0zjnnnJNSSumcc85JKaV0zjnn" +
            "pJRSOueccwIAgAocAAACbBTZnGAkqNCQlQBAKgCAwXEsy/M8TxRNU5MkTfM8zxNNVdUkSdM8TxRNU1V5nueJoiiKpqryPM8TRVE0" +
            "TVXluqIoiqZoqqpKdkVPFE1TVV0VoiiKpqmqrgvTFEXTVFXXhSybpqq6quzCtk1TNVXVdYHrqqrryjJwXdV0VdkVAACe4AAAVGDD" +
            "6ggnRWOBhYasBAAyAAAIQhBSSiGklEJIKYWQUgohAQAAAw4AAAEmlIFCQ1YCAKkAAAAhUkoppZRSIqWklFJKKaVUzEkppZRSSiml" +
            "lFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSiml" +
            "lFJCCKEAQOwKB4CdCBtWRzgpGgssNGQlABAOAAAYgxBjEFJqLcYKIaUglNJai7lWCDEGoZTWWqwxaMw5KSm1GGOMQWPOSUkpxhhr" +
            "DSqFkFJrLcaaY3AthJRaizHG2oMQqrUWY6y55hyEcC2lGGvNNecghM4x1pprzj0HIXSOMdaac849CCF8zbXmWnPOQQghbO0155xz" +
            "DkIIIXzPQecadPBBCOFzzTnnnAsAMHlwAIBKsHGGlaSzwtHgQkNWAgC5AQCEMUox5pxz0EEIIYQQUmoZY8w5CCGUUkoppaSUMsaY" +
            "c9BBCCGEUkpJqXXOOecghFBKKaWUklLKmHPOQQihlFJKKSWl1DnnIIQQQimllFJKSqlzzkEIIYRSSimllNRSCB2EEEIppZRSSikp" +
            "pZQ6ByGEUkoppZRSUksthRBCKKWUUkoppaSUUgohhFJKKaWUUkppqaUUQiillFJKKaWU0lJKKaVSSimllFJKKSmlllJLpZRSSiml" +
            "lJJKSimllEoppZRSSimllJRaaimVUkoppZRSSikptdRSSqmUUkoppZRSUmoptZRaKamUUkoppaSUUkoppVJKKaWUUkppLbWUWmsp" +
            "lVJKKaWU1FpqLbWUUiqllFJKKaUAAKADBwCAACMqLcROM648AkcUMkxAAQAAIAAgwAQQGCAoGIUgQBgBAQAAAAAAAYAPAICkAAiI" +
            "iGbO4AAhQWGBocHhASICAAAQQAAAAAAAAAAAAAFPZ2dTAARgCQAAAAAAACYzKq8CAAAAiP6eKwtna2RhY2ZqYWJfYI4oLY4oLXzA" +
            "ZhlAhKqqqhKKyShhpDRSTNnYiBgdQmum+5LMpO2+m7TZtsFsm1VkmyTa2YbY98aqMBOVibUvk7V3tkAzRYhwe+r1yQIh/BayqhFF" +
            "n6Ihp1mXVSKi67OA1RD56t1V8QCiqqCIqoLCB6wlAKFGqGpMBGzJyOC0CVK0CMQYQ2zaTLJ1dTtcdHrYNpa11zRpl1mN2FtWkmYt" +
            "nUP6mn8dWzYqc8TK2pqk7ZBp2kYke5elLamZbklX0toZgV6UMObS4ymp62nTI3vM6OM9AJ4pAs8UAR+w5gJgqKGGDopKpECkEDiG" +
            "oGRMxHSQI9Yh29amiTHk7zxVTDeXNp6tppEkusav2isxm4g/Nmq6Z1GTWdXoVJidoqJW8ZC6i+sMtq7YRRqJ0JlsOVTCWtZdWe/+" +
            "dwGeKgJPFYEJAEjVcwFQDVurqmMgCAK2ggM4IYtkEI6BhbKsWdlY1HreHz2rnD3qw7NXzEFqcXtkWZt7xZAQEpKo3UqltnPq0W/b" +
            "gKOgzTi440CPSDM6iESfqqr05xrzeLcFniqMpwrDB6wlAKEK1daJmAYLJSNOxWwghSOgZBB4ptk7G1GHabKTWWk13aykkUkdjCUO" +
            "VCebmfWOSGG5HOfdt9ea2b+Tbip/TsXHd31DtiqeTiPpXrCsKOzbrJScZ/64B98DoqpTRFWnmBAApMolAGELVaiOEWwbBckxkUhJ" +
            "DrZDiCgujqGS5axMY+wOm066DaH7itI0MivJnlhN0smsmJBkTxP++pH2kcPZ80kKD/MIaVbf91HEL72ENTzhuYHt6Sq1kK/srllv" +
            "oioIURWECSBAql4CYEeooVqRKNkEwAEkkwgBHGQt1kgys0KThRo2adQkYuVwEtLMvkXcyvtsTlltZW2rW0LW1mAsaRKJLtYubaJS" +
            "22TjE3H16zArEYltp4i9odPYVkSbpo1jHSXe8WffFJYrCssVBU9CAlC9A2BrQxU6EgnREliEEEIKhbSjEkJKttXs6ayDjEpGV0TS" +
            "NiTpHg21xF0Dt/Qk907d3PONLaQbqSqtdutkKRfj063qa+RtdqS55wbdxDOfo1VD33/e0wWiqgtEVRfwBAGgcgcgVFWoasDEGGwJ" +
            "rGglkjEYHIky2aorrLZm1UgW6JiWu1IJ2ezLsgVp2RKqUvScV7Q5bNlPNueIV+YRzVNF2ejxl9926qUd2nlqP+Dd3amSl5/bF5cs" +
            "A54qgp8qgn3AWgJg2EK1RcCRFCgpY2djgJQtW4Jk2KVj06xmrRmapCtttsZHew6x6RqVZM9uUqpdm+lU219pzHb3OVuqGM1MVJw9" +
            "ZyuQYSV7SFBtcrRJ7fSm7YZr0lELimFzrYphc618QD83HKuqiojBDlGgZFZZs0/Nvq1Y21rdqkuTBkiF666/Svyu/UompNFZZh9r" +
            "1tTs20rWrHyMj5Pz9sPxtSkLxHXiXvaMp7Yw4/fsd8QzdSq5Sh0G8Exe";

    private static byte[] Fixture() => Convert.FromBase64String(FixtureBase64);

    [Fact]
    public void DecodeStopsAtTheOggFinalGranule()
    {
        var pcm = VorbisOgg.Decode(Fixture());
        Assert.True(pcm.IsOk, pcm.Error);
        Assert.Equal(FixtureChannels, pcm.Value!.Channels);
        Assert.Equal(FixtureRate, pcm.Value.SampleRate);
        Assert.Equal(FixtureFrames, pcm.Value.Samples[0].Length);
        Assert.Equal(FixtureFrames, pcm.Value.Samples[1].Length);
    }

    [Fact]
    public void ChunksConcatenateToTheWholeDecode()
    {
        byte[] file = Fixture();
        var whole = VorbisOgg.Decode(file).Value!;
        var reader = VorbisOgg.Open(file);
        Assert.True(reader.IsOk, reader.Error);
        Assert.Equal((long)FixtureFrames, reader.Value!.TotalFrames);
        var collected = new List<float>[FixtureChannels];
        for (int ch = 0; ch < FixtureChannels; ch++) collected[ch] = [];
        int chunks = 0;
        while (true)
        {
            var chunk = reader.Value.ReadChunk(100);
            Assert.True(chunk.IsOk, chunk.Error);
            if (chunk.Value is not { } pcm) break;
            chunks++;
            Assert.True(pcm.Samples[0].Length <= 100);
            for (int ch = 0; ch < FixtureChannels; ch++) collected[ch].AddRange(pcm.Samples[ch]);
        }
        Assert.Equal(24, chunks);
        for (int ch = 0; ch < FixtureChannels; ch++) Assert.Equal(whole.Samples[ch], collected[ch].ToArray());
    }

    [Fact]
    public void FirstChunkArrivesBeforeTheFileIsFinished()
    {
        var reader = VorbisOgg.Open(Fixture());
        Assert.True(reader.IsOk, reader.Error);
        var first = reader.Value!.ReadChunk(64);
        Assert.True(first.IsOk, first.Error);
        Assert.Equal(64, first.Value!.Samples[0].Length);
    }

    [Fact]
    public void PeaksMatchTheMinimumAndMaximumOfEachBucket()
    {
        byte[] file = Fixture();
        var whole = VorbisOgg.Decode(file).Value!;
        var peaks = VorbisOgg.Peaks(file, 128);
        Assert.True(peaks.IsOk, peaks.Error);
        var value = peaks.Value!;
        Assert.Equal((long)FixtureFrames, value.Frames);
        Assert.Equal(19, value.Minimum.Length / FixtureChannels);
        for (int bucket = 0; bucket < 19; bucket++)
        {
            for (int ch = 0; ch < FixtureChannels; ch++)
            {
                float[] samples = whole.Samples[ch][(bucket * 128)..Math.Min(FixtureFrames, bucket * 128 + 128)];
                Assert.Equal(samples.Min(), value.Minimum[bucket * FixtureChannels + ch]);
                Assert.Equal(samples.Max(), value.Maximum[bucket * FixtureChannels + ch]);
            }
        }
    }

    [Fact]
    public void WaveExportHasOneHeaderAndAllFrames()
    {
        var wav = VorbisOgg.DecodeToWav(Fixture());
        Assert.True(wav.IsOk, wav.Error);
        Assert.Equal(44 + FixtureFrames * FixtureChannels * 2, wav.Value!.Length);
        Assert.Equal("RIFF", System.Text.Encoding.ASCII.GetString(wav.Value, 0, 4));
        Assert.Equal("WAVE", System.Text.Encoding.ASCII.GetString(wav.Value, 8, 4));
    }

    [Fact]
    public void ZeroSizedChunksAreRefused()
    {
        var reader = VorbisOgg.Open(Fixture());
        Assert.False(reader.Value!.ReadChunk(0).IsOk);
    }
}
