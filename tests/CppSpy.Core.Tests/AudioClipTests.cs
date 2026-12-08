using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class AudioClipTests
{
    [Fact]
    public void WaveHeaderMatchesTheRiffLayout()
    {
        byte[] data = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        byte[] expected =
        [
            0x52, 0x49, 0x46, 0x46, 52, 0, 0, 0, 0x57, 0x41, 0x56, 0x45,
            0x66, 0x6D, 0x74, 0x20, 16, 0, 0, 0, 1, 0, 2, 0,
            0x44, 0xAC, 0, 0, 0x10, 0xB1, 0x02, 0x00, 4, 0, 16, 0,
            0x64, 0x61, 0x74, 0x61, 16, 0, 0, 0,
        ];

        var wav = WaveWriter.Write(2, 44100, 16, false, data);

        Assert.True(wav.IsOk, wav.Error);
        Assert.Equal(expected.Concat(data), wav.Value!);
    }

    [Fact]
    public void WaveDropsAPartialFrame()
    {
        var wav = WaveWriter.Write(2, 8000, 8, false, [1, 2, 3, 4, 5]).Value!;

        Assert.Equal(44 + 4, wav.Length);
        Assert.Equal(4u, BinaryPrimitives.ReadUInt32LittleEndian(wav.AsSpan(40)));
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16LittleEndian(wav.AsSpan(20)));
    }

    [Fact]
    public void WaveRejectsUnsupportedWidths()
    {
        Assert.Equal("wav sample width is not supported", WaveWriter.Write(1, 8000, 12, false, [0, 0]).Error);
        Assert.Equal("wav float samples must be 32 bits", WaveWriter.Write(1, 8000, 16, true, [0, 0]).Error);
    }

    [Fact]
    public void ParsesAPcm16Bank()
    {
        byte[] bank = Bank(version: 1, mode: 2, sampleHeaders: [SampleHeader(next: false, frequencyIndex: 8, channels: 2, offset: 0, frames: 4)], data: Enumerable.Range(0, 16).Select(i => (byte)i).ToArray());

        var result = Fsb5.Parse(bank);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(Fsb5.Format.Pcm16, result.Value!.Format);
        var sample = Assert.Single(result.Value.Samples);
        Assert.Equal(2, sample.Channels);
        Assert.Equal(44100, sample.Frequency);
        Assert.Equal(4, sample.Frames);
        Assert.Equal(Enumerable.Range(0, 16).Select(i => (byte)i), sample.Data);
    }

    [Fact]
    public void FrequencyChunkOverridesTheTable()
    {
        byte[] chunk = [0x08, 0x00, 0x00, 0x04, 0x22, 0x56, 0x00, 0x00];
        byte[] bank = Bank(version: 1, mode: 2, sampleHeaders: [SampleHeader(next: true, frequencyIndex: 0, channels: 1, offset: 0, frames: 4), chunk], data: new byte[8]);

        var sample = Assert.Single(Fsb5.Parse(bank).Value!.Samples);

        Assert.Equal(22050, sample.Frequency);
        Assert.Equal(1, sample.Channels);
    }

    [Fact]
    public void RejectsBadFsb5Headers()
    {
        Assert.Equal("not an fsb5 bank", Fsb5.Parse(new byte[64]).Error);
        Assert.Equal("fsb5 header is truncated", Fsb5.Parse("FSB5"u8.ToArray()).Error);
        Assert.Equal("unknown fsb5 sound format 99", Fsb5.Parse(Bank(version: 1, mode: 99, sampleHeaders: [SampleHeader(false, 8, 1, 0, 1)], data: new byte[2])).Error);
        byte[] truncated = Bank(version: 1, mode: 2, sampleHeaders: [SampleHeader(false, 8, 1, 0, 1)], data: new byte[2]);
        BinaryPrimitives.WriteUInt32LittleEndian(truncated.AsSpan(20), 100);
        Assert.Equal("fsb5 bank is truncated", Fsb5.Parse(truncated).Error);
    }

    [Fact]
    public void ParsesAnAudioClipWithInlineData()
    {
        byte[] clip = Clip(source: "", offset: 0, size: 6, compression: 0, streamOrInline: [1, 2, 3, 4, 5, 6]);

        var info = AudioClipReader.ParseFields(clip, false).Value!;

        Assert.Equal("Clip", info.Name);
        Assert.Equal(2, info.Channels);
        Assert.Equal(44100, info.Frequency);
        Assert.Equal(16, info.BitsPerSample);
        Assert.Equal(1.5f, info.Length);
        Assert.Equal(0, info.SubsoundIndex);
        Assert.Equal(0, info.CompressionFormat);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, info.Inline);
    }

    [Fact]
    public void ReadsStreamedAudioFromTheResourceFile()
    {
        byte[] clip = Clip(source: "archive:/CAB-1/CAB-1.resS", offset: 2, size: 4, compression: 0, streamOrInline: []);
        var info = AudioClipReader.ParseFields(clip, false).Value!;
        var streams = new Dictionary<string, StreamSource>(StringComparer.OrdinalIgnoreCase) { ["cab-1.ress"] = StreamSource.FromBytes("cab-1.ress", [9, 9, 1, 2, 3, 4, 9]) };

        var payload = AudioClipReader.Payload(info, streams);

        Assert.Equal(new byte[] { 1, 2, 3, 4 }, payload.Value);
        Assert.Equal("stream CAB-1.resS is not in the loaded files", AudioClipReader.Payload(info, new Dictionary<string, StreamSource>()).Error);
    }

    [Fact]
    public void RejectsStreamRangesPastTheFile()
    {
        byte[] clip = Clip(source: "archive:/CAB-1/CAB-1.resS", offset: 5, size: 4, compression: 0, streamOrInline: []);
        var info = AudioClipReader.ParseFields(clip, false).Value!;
        var streams = new Dictionary<string, StreamSource>(StringComparer.OrdinalIgnoreCase) { ["CAB-1.resS"] = StreamSource.FromBytes("CAB-1.resS", new byte[6]) };

        Assert.Equal("audio data is out of range of its stream", AudioClipReader.Payload(info, streams).Error);
    }

    [Fact]
    public void PcmClipExportsAsWav()
    {
        byte[] clip = Clip(source: "", offset: 0, size: 8, compression: 0, streamOrInline: [1, 2, 3, 4, 5, 6, 7, 8]);
        var info = AudioClipReader.ParseFields(clip, false).Value!;

        var export = AudioClipReader.ToExport(info, new Dictionary<string, StreamSource>()).Value!;

        Assert.Equal(".wav", export.Extension);
        Assert.Null(export.Note);
        Assert.Equal(44 + 8, export.Bytes.Length);
        Assert.Equal("RIFF"u8.ToArray(), export.Bytes[..4]);
    }

    [Fact]
    public void Pcm16BankExportsAsWav()
    {
        byte[] bank = Bank(version: 1, mode: 2, sampleHeaders: [SampleHeader(false, 8, 2, 0, 4)], data: Enumerable.Range(0, 16).Select(i => (byte)i).ToArray());
        byte[] clip = Clip(source: "archive:/CAB-2/CAB-2.resS", offset: 0, size: bank.Length, compression: 0, streamOrInline: []);
        var info = AudioClipReader.ParseFields(clip, false).Value!;
        var streams = new Dictionary<string, StreamSource>(StringComparer.OrdinalIgnoreCase) { ["CAB-2.resS"] = StreamSource.FromBytes("CAB-2.resS", bank) };

        var export = AudioClipReader.ToExport(info, streams).Value!;

        Assert.Equal(".wav", export.Extension);
        Assert.Equal(44 + 16, export.Bytes.Length);
        Assert.Equal((ushort)16, BinaryPrimitives.ReadUInt16LittleEndian(export.Bytes.AsSpan(34)));
    }

    [Fact]
    public void OtherCodecsExportTheBankWithANote()
    {
        byte[] bank = Bank(version: 1, mode: 15, sampleHeaders: [SampleHeader(false, 8, 2, 0, 4)], data: new byte[16]);
        byte[] clip = Clip(source: "archive:/CAB-3/CAB-3.resS", offset: 0, size: bank.Length, compression: 1, streamOrInline: []);
        var info = AudioClipReader.ParseFields(clip, false).Value!;
        var streams = new Dictionary<string, StreamSource>(StringComparer.OrdinalIgnoreCase) { ["CAB-3.resS"] = StreamSource.FromBytes("CAB-3.resS", bank) };

        var export = AudioClipReader.ToExport(info, streams).Value!;

        Assert.Equal(".fsb", export.Extension);
        Assert.Equal(bank, export.Bytes);
        Assert.StartsWith("vorbis audio could not be rebuilt as ogg (sample has no vorbis chunk)", export.Note);
    }

    private static byte[] Bank(int version, int mode, byte[][] sampleHeaders, byte[] data)
    {
        var headers = sampleHeaders.SelectMany(h => h).ToArray();
        var bytes = new List<byte>();
        bytes.AddRange("FSB5"u8.ToArray());
        bytes.AddRange(LittleEndian(version, 1, headers.Length, 0, data.Length, mode));
        bytes.AddRange(new byte[32]);
        bytes.AddRange(headers);
        bytes.AddRange(data);
        return bytes.ToArray();
    }

    private static byte[] SampleHeader(bool next, int frequencyIndex, int channels, long offset, long frames)
    {
        ulong raw = (next ? 1UL : 0UL) | ((ulong)frequencyIndex << 1) | ((ulong)(channels - 1) << 5) | ((ulong)(offset / 16) << 6) | ((ulong)frames << 34);
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, raw);
        return bytes;
    }

    private static byte[] LittleEndian(params int[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4), values[i]);
        return bytes;
    }

    private static byte[] Clip(string source, long offset, long size, int compression, byte[] streamOrInline)
    {
        var bytes = new List<byte>();
        bytes.AddRange(Text("Clip"));
        bytes.AddRange(LittleEndian(0, 2, 44100, 16));
        bytes.AddRange(new byte[] { 0, 0, 0xC0, 0x3F });
        bytes.AddRange(new byte[4]);
        bytes.AddRange(new byte[4]);
        bytes.AddRange(new byte[] { 1, 0, 0, 0 });
        bytes.AddRange(Text(source));
        bytes.AddRange(BitConverter.GetBytes(offset));
        bytes.AddRange(BitConverter.GetBytes(size));
        bytes.AddRange(LittleEndian(compression));
        bytes.AddRange(streamOrInline);
        return bytes.ToArray();
    }

    private static byte[] Text(string value)
    {
        var encoded = Encoding.UTF8.GetBytes(value);
        var bytes = new List<byte>();
        bytes.AddRange(LittleEndian(encoded.Length));
        bytes.AddRange(encoded);
        while (bytes.Count % 4 != 0) bytes.Add(0);
        return bytes.ToArray();
    }
}
