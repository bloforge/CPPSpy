using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

public sealed record FsbVorbisStream(byte[] IdentificationHeader, byte[] CommentHeader, byte[] SetupHeader, IReadOnlyList<byte[]> Packets)
{
    internal const int ShortBlockSize = 256;
    internal const int LongBlockSize = 2048;
    private const byte ShortBlockExponent = 8;
    private const byte LongBlockExponent = 11;

    public static Result<FsbVorbisStream> Read(Fsb5.Sample sample)
    {
        if (sample.VorbisCrc is not { } crc) return Result<FsbVorbisStream>.Fail("sample has no vorbis chunk");
        if (sample.Channels is < 1 or > 255) return Result<FsbVorbisStream>.Fail("vorbis channel count is out of range");
        if (sample.Frequency <= 0) return Result<FsbVorbisStream>.Fail("vorbis sample rate is not valid");
        var setup = FsbVorbisSetups.Find(crc);
        if (!setup.IsOk) return Result<FsbVorbisStream>.Fail(setup.Error!);
        var packets = ReadPackets(sample.Data);
        if (!packets.IsOk) return Result<FsbVorbisStream>.Fail(packets.Error!);
        return Result<FsbVorbisStream>.Ok(new FsbVorbisStream(
            BuildIdentificationHeader(sample.Channels, sample.Frequency), BuildCommentHeader(), setup.Value!, packets.Value!));
    }

    internal static Result<IReadOnlyList<byte[]>> ReadPackets(byte[] data)
    {
        var packets = new List<byte[]>();
        int at = 0;
        while (at + 2 <= data.Length)
        {
            int size = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(at));
            at += 2;
            if (size == 0) break;
            if (size > data.Length - at) return Result<IReadOnlyList<byte[]>>.Fail("vorbis packet is out of range of its sample");
            packets.Add(data.AsSpan(at, size).ToArray());
            at += size;
        }
        if (packets.Count == 0) return Result<IReadOnlyList<byte[]>>.Fail("vorbis sample has no packets");
        return Result<IReadOnlyList<byte[]>>.Ok(packets);
    }

    internal static byte[] BuildIdentificationHeader(int channels, int frequency)
    {
        byte[] header = new byte[30];
        header[0] = 0x01;
        "vorbis"u8.CopyTo(header.AsSpan(1));
        header[11] = (byte)channels;
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12), (uint)frequency);
        header[28] = (byte)((LongBlockExponent << 4) | ShortBlockExponent);
        header[29] = 0x01;
        return header;
    }

    internal static byte[] BuildCommentHeader()
    {
        byte[] header = new byte[16];
        header[0] = 0x03;
        "vorbis"u8.CopyTo(header.AsSpan(1));
        header[15] = 0x01;
        return header;
    }
}
