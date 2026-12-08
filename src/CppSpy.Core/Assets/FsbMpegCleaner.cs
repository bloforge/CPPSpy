namespace CppSpy.Core.Assets;

public static class FsbMpegCleaner
{
    private static readonly int[] Mpeg1Layer3Bitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320, 0];
    private static readonly int[] Mpeg2Layer3Bitrates = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160, 0];

    public static Result<byte[]> Clean(byte[] data, int channels)
    {
        if (channels < 1 || channels > 2) return Result<byte[]>.Fail("fsb mpeg with more than two channels is not supported");
        int padding = channels > 2 ? 16 : 4;
        var output = new MemoryStream(data.Length);
        int position = 0;
        int frames = 0;
        while (data.Length - position >= 4)
        {
            var header = FrameHeader.Read(data, position);
            if (!header.IsOk) return Result<byte[]>.Fail(header.Error!);
            int length = header.Value!.Length;
            if (length > data.Length - position) break;
            output.Write(data, position, length);
            frames++;
            int remainder = length % padding;
            position += length + (remainder == 0 ? 0 : padding - remainder);
        }
        if (frames == 0) return Result<byte[]>.Fail("fsb mpeg has no frames");
        return Result<byte[]>.Ok(output.ToArray());
    }

    private sealed record FrameHeader(int Length)
    {
        public static Result<FrameHeader> Read(byte[] data, int position)
        {
            uint word = (uint)(data[position] << 24 | data[position + 1] << 16 | data[position + 2] << 8 | data[position + 3]);
            if ((word & 0xffe00000) != 0xffe00000) return Result<FrameHeader>.Fail($"mpeg frame sync is missing at 0x{position:x}");
            int version = (int)(word >> 19) & 3;
            int layer = (int)(word >> 17) & 3;
            int bitrateIndex = (int)(word >> 12) & 0xf;
            int sampleRateIndex = (int)(word >> 10) & 3;
            int padding = (int)(word >> 9) & 1;
            if (version == 1 || layer != 1) return Result<FrameHeader>.Fail("only mpeg layer 3 is supported in fsb");
            if (bitrateIndex is 0 or 15 || sampleRateIndex == 3) return Result<FrameHeader>.Fail($"mpeg frame header is not valid at 0x{position:x}");
            bool mpeg1 = version == 3;
            int bitrate = (mpeg1 ? Mpeg1Layer3Bitrates : Mpeg2Layer3Bitrates)[bitrateIndex] * 1000;
            int rate = version switch
            {
                3 => new[] { 44100, 48000, 32000 }[sampleRateIndex],
                2 => new[] { 22050, 24000, 16000 }[sampleRateIndex],
                _ => new[] { 11025, 12000, 8000 }[sampleRateIndex],
            };
            int length = (mpeg1 ? 144 : 72) * bitrate / rate + padding;
            return Result<FrameHeader>.Ok(new FrameHeader(length));
        }
    }
}
