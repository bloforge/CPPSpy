using System.Buffers.Binary;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class AudioClipVorbisTests
{
    private const uint MonoCrc = 0x84199294;

    [Fact]
    public void VorbisBanksExportAsOgg()
    {
        byte[] bank = Bank(MonoCrc, frames: 5, packets: [0x01, 0x00, 0x00, 0x01, 0x00, 0x02]);
        var info = Clip(bank);

        var export = AudioClipReader.ToExport(info, new Dictionary<string, StreamSource>()).Value!;

        Assert.Equal(".ogg", export.Extension);
        Assert.Null(export.Note);
        Assert.Equal("OggS"u8.ToArray(), export.Bytes.AsSpan(0, 4).ToArray());
        Assert.Equal(5ul, LastGranule(export.Bytes));
    }

    [Fact]
    public void VorbisBanksWithoutASetupKeepTheBankWithANote()
    {
        byte[] bank = Bank(0x00000001, frames: 5, packets: [0x01, 0x00, 0x00]);

        var export = AudioClipReader.ToExport(Clip(bank), new Dictionary<string, StreamSource>()).Value!;

        Assert.Equal(".fsb", export.Extension);
        Assert.Equal(bank, export.Bytes);
        Assert.Equal("vorbis audio could not be rebuilt as ogg (no vorbis setup header for fsb crc 0x00000001). The fsb bank was written as it is", export.Note);
    }

    private static AudioClipReader.Info Clip(byte[] bank) =>
        new("Clip", 1, 44100, 16, 0.1f, 0, 0, "", 0, bank.Length, bank);

    private static byte[] Bank(uint crc, int frames, byte[] packets)
    {
        var bytes = new List<byte>();
        bytes.AddRange("FSB5"u8.ToArray());
        bytes.AddRange(LittleEndian(1, 1, 16, 0, packets.Length, 15));
        bytes.AddRange(new byte[32]);
        bytes.AddRange(SampleHeader(frames));
        bytes.AddRange(VorbisChunk(crc));
        bytes.AddRange(packets);
        return bytes.ToArray();
    }

    private static byte[] SampleHeader(int frames)
    {
        ulong raw = 1UL | ((ulong)8 << 1) | ((ulong)frames << 34);
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt64LittleEndian(bytes, raw);
        return bytes;
    }

    private static byte[] VorbisChunk(uint crc)
    {
        var bytes = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, (11u << 25) | (4u << 1));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), crc);
        return bytes;
    }

    private static byte[] LittleEndian(params int[] values)
    {
        var bytes = new byte[values.Length * 4];
        for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(i * 4), values[i]);
        return bytes;
    }

    private static ulong LastGranule(byte[] bytes)
    {
        ulong granule = 0;
        int at = 0;
        while (at < bytes.Length)
        {
            int count = bytes[at + 26];
            int body = 0;
            for (int i = 0; i < count; i++) body += bytes[at + 27 + i];
            granule = BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(at + 6));
            at += 27 + count + body;
        }
        return granule;
    }
}
