namespace CppSpy.Core.Assets;

internal sealed record VorbisIdentification(int Channels, int SampleRate, int BlockSizeShort, int BlockSizeLong)
{
    public static Result<VorbisIdentification> Parse(byte[] packet)
    {
        if (packet.Length < 30 || packet[0] != 1 || !VorbisSetup.HasMagic(packet))
            return Result<VorbisIdentification>.Fail("not a vorbis identification header");
        try
        {
            var reader = new VorbisBitReader(packet[7..]);
            if (reader.Read(32) != 0) return Result<VorbisIdentification>.Fail("unsupported vorbis version");
            int channels = reader.ReadInt(8);
            int rate = reader.ReadInt(32);
            reader.Skip(96);
            int blockSizes = reader.ReadInt(8);
            int shortBlock = 1 << (blockSizes & 0xf);
            int longBlock = 1 << (blockSizes >> 4);
            if (channels < 1) return Result<VorbisIdentification>.Fail("vorbis stream has no channels");
            if (rate < 1) return Result<VorbisIdentification>.Fail("vorbis sample rate is not valid");
            if (shortBlock < 64 || longBlock > 8192 || shortBlock > longBlock)
                return Result<VorbisIdentification>.Fail("vorbis block sizes are not valid");
            if (!reader.ReadBit()) return Result<VorbisIdentification>.Fail("vorbis identification framing bit is not set");
            return Result<VorbisIdentification>.Ok(new VorbisIdentification(channels, rate, shortBlock, longBlock));
        }
        catch (VorbisFormatException exception)
        {
            return Result<VorbisIdentification>.Fail(exception.Message);
        }
    }
}
