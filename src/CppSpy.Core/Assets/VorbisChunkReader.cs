namespace CppSpy.Core.Assets;

public sealed class VorbisChunkReader
{
    private readonly VorbisStreamDecoder _decoder;
    private readonly List<byte[]> _packets;
    private readonly long _totalFrames;
    private int _nextPacket;
    private long _delivered;

    internal VorbisChunkReader(VorbisStreamDecoder decoder, int channels, int sampleRate, List<byte[]> packets, long granule)
    {
        _decoder = decoder;
        _packets = packets;
        Channels = channels;
        SampleRate = sampleRate;
        _totalFrames = granule;
    }

    public int Channels { get; }

    public int SampleRate { get; }

    public long TotalFrames => _totalFrames;

    public Result<VorbisPcm?> ReadChunk(int maxFrames)
    {
        if (maxFrames < 1) return Result<VorbisPcm?>.Fail("chunk size must be at least one frame");
        try
        {
            while (_decoder.Available < maxFrames && _nextPacket < _packets.Count)
            {
                _decoder.DecodePacket(_packets[_nextPacket++]);
            }
        }
        catch (Exception exception) when (exception is VorbisFormatException or IndexOutOfRangeException or ArgumentException)
        {
            return Result<VorbisPcm?>.Fail(exception is VorbisFormatException ? exception.Message : "vorbis packet is corrupt");
        }

        long limit = _totalFrames >= 0 ? _totalFrames - _delivered : long.MaxValue;
        int take = (int)Math.Min(Math.Min(maxFrames, _decoder.Available), limit);
        if (take == 0) return Result<VorbisPcm?>.Ok(null);
        _delivered += take;
        return Result<VorbisPcm?>.Ok(new VorbisPcm(Channels, SampleRate, _decoder.Take(take)));
    }
}
