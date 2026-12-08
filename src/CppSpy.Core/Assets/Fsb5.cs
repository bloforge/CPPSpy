using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Assets;

public static class Fsb5
{
    public enum Format
    {
        None = 0,
        Pcm8 = 1,
        Pcm16 = 2,
        Pcm24 = 3,
        Pcm32 = 4,
        PcmFloat = 5,
        GcAdpcm = 6,
        ImaAdpcm = 7,
        Vag = 8,
        HeVag = 9,
        Xma = 10,
        Mpeg = 11,
        Celt = 12,
        At9 = 13,
        Xwma = 14,
        Vorbis = 15,
    }

    public sealed record Sample(int Channels, int Frequency, long Frames, byte[] Data, uint? VorbisCrc = null);

    public sealed record Bank(Format Format, IReadOnlyList<Sample> Samples);

    private const int BaseHeaderSize = 60;
    private const int MaxFormat = 15;
    private const int SampleHeaderSize = 8;
    private const int FrequencyChunk = 2;
    private const int ChannelsChunk = 1;
    private const int VorbisChunk = 11;
    private static readonly int[] FrequencyTable = [0, 8000, 11000, 11025, 16000, 22050, 24000, 32000, 44100, 48000];

    public static bool IsBank(ReadOnlySpan<byte> data) => data.Length >= 4 && data[..4].SequenceEqual("FSB5"u8);

    public static Result<Bank> Parse(byte[] data)
    {
        if (!IsBank(data)) return Result<Bank>.Fail("not an fsb5 bank");
        if (data.Length < BaseHeaderSize) return Result<Bank>.Fail("fsb5 header is truncated");
        uint version = U32(data, 4);
        uint count = U32(data, 8);
        uint sampleHeadersSize = U32(data, 12);
        uint nameTableSize = U32(data, 16);
        uint dataSize = U32(data, 20);
        uint mode = U32(data, 24);
        long headerSize = version == 0 ? BaseHeaderSize + 4 : BaseHeaderSize;
        if (version == 0 && data.Length < headerSize) return Result<Bank>.Fail("fsb5 header is truncated");
        if (mode > MaxFormat) return Result<Bank>.Fail($"unknown fsb5 sound format {mode}");
        long headersEnd = headerSize + sampleHeadersSize;
        long dataStart = headersEnd + nameTableSize;
        if (dataStart + dataSize > data.Length) return Result<Bank>.Fail("fsb5 bank is truncated");
        if (count > sampleHeadersSize / SampleHeaderSize || headersEnd > data.Length) return Result<Bank>.Fail("fsb5 sample count is out of range");

        var headers = new List<(int Channels, int Frequency, long Frames, long Offset, uint? VorbisCrc)>();
        long at = headerSize;
        for (int i = 0; i < count; i++)
        {
            if (at + SampleHeaderSize > headersEnd) return Result<Bank>.Fail("fsb5 sample header is truncated");
            ulong raw = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan((int)at, 8));
            at += SampleHeaderSize;
            bool more = Bits(raw, 0, 1) != 0;
            int frequencyIndex = (int)Bits(raw, 1, 4);
            int channels = (int)Bits(raw, 5, 1) + 1;
            long offset = (long)Bits(raw, 6, 28) * 16;
            long frames = (long)Bits(raw, 34, 30);
            int frequency = frequencyIndex < FrequencyTable.Length ? FrequencyTable[frequencyIndex] : 0;
            uint? vorbisCrc = null;
            while (more)
            {
                if (at + 4 > headersEnd) return Result<Bank>.Fail("fsb5 sample header is truncated");
                uint chunk = U32(data, at);
                at += 4;
                more = Bits(chunk, 0, 1) != 0;
                long size = (long)Bits(chunk, 1, 24);
                uint type = (uint)Bits(chunk, 25, 7);
                if (at + size > headersEnd) return Result<Bank>.Fail("fsb5 sample chunk is out of range");
                if (type == FrequencyChunk && size == 4) frequency = (int)U32(data, at);
                else if (type == ChannelsChunk && size == 1) channels = data[at];
                else if (type == VorbisChunk && size >= 4) vorbisCrc = U32(data, at);
                at += size;
            }
            if (frequency <= 0) return Result<Bank>.Fail("fsb5 sample has no valid frequency");
            if (channels <= 0) return Result<Bank>.Fail("fsb5 sample has no channels");
            headers.Add((channels, frequency, frames, offset, vorbisCrc));
        }

        var samples = new List<Sample>(headers.Count);
        for (int i = 0; i < headers.Count; i++)
        {
            long start = headers[i].Offset;
            long end = i + 1 < headers.Count ? headers[i + 1].Offset : dataSize;
            if (start < 0 || end < start || end > dataSize) return Result<Bank>.Fail("fsb5 sample data is out of range");
            var bytes = data.AsSpan((int)(dataStart + start), (int)(end - start)).ToArray();
            samples.Add(new Sample(headers[i].Channels, headers[i].Frequency, headers[i].Frames, bytes, headers[i].VorbisCrc));
        }
        return Result<Bank>.Ok(new Bank((Format)mode, samples));
    }

    public static string Describe(Format format) => format switch
    {
        Format.Pcm8 => "PCM 8-bit",
        Format.Pcm16 => "PCM 16-bit",
        Format.Pcm24 => "PCM 24-bit",
        Format.Pcm32 => "PCM 32-bit",
        Format.PcmFloat => "PCM float",
        Format.Vorbis => "Vorbis",
        Format.Mpeg => "MPEG",
        _ => format.ToString(),
    };

    private static ulong Bits(ulong value, int start, int length) => (value >> start) & ((1UL << length) - 1);

    private static uint U32(byte[] data, long at) => BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)at, 4));
}
