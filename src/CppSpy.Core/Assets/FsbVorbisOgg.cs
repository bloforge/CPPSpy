namespace CppSpy.Core.Assets;

internal static class FsbVorbisOgg
{
    private const uint Serial = 0x43505350;

    public static Result<byte[]> Build(Fsb5.Sample sample)
    {
        var stream = FsbVorbisStream.Read(sample);
        if (!stream.IsOk) return Result<byte[]>.Fail(stream.Error!);
        var modes = VorbisSetupModes.Parse(stream.Value!.SetupHeader, sample.Channels);
        if (!modes.IsOk) return Result<byte[]>.Fail(modes.Error!);
        var positions = Positions(stream.Value.Packets, modes.Value!);
        if (!positions.IsOk) return Result<byte[]>.Fail(positions.Error!);

        var packets = new List<OggWriter.Packet>
        {
            new(stream.Value.IdentificationHeader, 0, true),
            new(stream.Value.CommentHeader, 0, true),
            new(stream.Value.SetupHeader, 0, true),
        };
        var audio = positions.Value!;
        for (int i = 0; i < stream.Value.Packets.Count; i++)
        {
            long granule = i == audio.Length - 1 && sample.Frames > 0 ? sample.Frames : audio[i];
            packets.Add(new OggWriter.Packet(stream.Value.Packets[i], granule, false));
        }
        return Result<byte[]>.Ok(OggWriter.Write(Serial, packets));
    }

    internal static Result<long[]> Positions(IReadOnlyList<byte[]> packets, VorbisSetupModes modes)
    {
        var sizes = new long[packets.Count];
        for (int i = 0; i < packets.Count; i++)
        {
            var size = BlockSize(packets[i], modes);
            if (!size.IsOk) return Result<long[]>.Fail(size.Error!);
            sizes[i] = size.Value;
        }
        var positions = new long[packets.Count];
        for (int i = 1; i < packets.Count; i++) positions[i] = positions[i - 1] + (sizes[i - 1] + sizes[i]) / 4;
        return Result<long[]>.Ok(positions);
    }

    private static Result<long> BlockSize(byte[] packet, VorbisSetupModes modes)
    {
        if ((packet[0] & 1) != 0) return Result<long>.Fail("vorbis packet is not audio");
        int bytes = (1 + modes.ModeBits + 7) / 8;
        if (packet.Length < bytes) return Result<long>.Fail("vorbis packet is truncated");
        int mode = 0;
        for (int bit = 0; bit < modes.ModeBits; bit++)
        {
            int position = 1 + bit;
            mode |= ((packet[position >> 3] >> (position & 7)) & 1) << bit;
        }
        if (mode >= modes.LongBlocks.Count) return Result<long>.Fail("vorbis packet mode is out of range");
        return Result<long>.Ok(modes.LongBlocks[mode] ? FsbVorbisStream.LongBlockSize : FsbVorbisStream.ShortBlockSize);
    }
}
