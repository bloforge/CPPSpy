using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

public static class SoundBankWriter
{
    private const int HeaderSize = 60;
    private const int SampleHeaderSize = 8;
    private const uint Version = 1;
    private const int FrequencyChunk = 2;
    private const int MaxFrequency = 0x7FFFFFFF;
    private static readonly int[] FrequencyTable = [0, 8000, 11000, 11025, 16000, 22050, 24000, 32000, 44100, 48000];

    public static Result<byte[]> Build(Pcm16Audio audio)
    {
        if (audio.Channels is < 1 or > 2) return Result<byte[]>.Fail("only mono and stereo sounds can be written to a bank");
        if (audio.Frequency is <= 0 or > MaxFrequency) return Result<byte[]>.Fail("sound frequency is not valid");
        if (audio.Data.Length == 0 || audio.Data.Length % (audio.Channels * 2) != 0) return Result<byte[]>.Fail("sound has no whole frames");
        long frames = audio.Data.Length / (audio.Channels * 2);
        if (frames >= 1L << 30) return Result<byte[]>.Fail("sound is too long for a bank");

        int frequencyIndex = Array.IndexOf(FrequencyTable, audio.Frequency);
        bool customFrequency = frequencyIndex < 0;
        int chunkBytes = customFrequency ? 8 : 0;
        int headersSize = SampleHeaderSize + chunkBytes;
        var output = new byte[HeaderSize + headersSize + audio.Data.Length];
        var span = output.AsSpan();
        "FSB5"u8.CopyTo(span);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], Version);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(span[12..], (uint)headersSize);
        BinaryPrimitives.WriteUInt32LittleEndian(span[16..], 0);
        BinaryPrimitives.WriteUInt32LittleEndian(span[20..], (uint)audio.Data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(span[24..], (uint)Fsb5.Format.Pcm16);

        ulong raw = (customFrequency ? 1UL : 0UL)
            | ((ulong)(customFrequency ? 0 : frequencyIndex) << 1)
            | ((ulong)(audio.Channels - 1) << 5)
            | ((ulong)frames << 34);
        int at = HeaderSize;
        BinaryPrimitives.WriteUInt64LittleEndian(span[at..], raw);
        at += SampleHeaderSize;
        if (customFrequency)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(span[at..], (uint)(FrequencyChunk << 25) | (4u << 1));
            BinaryPrimitives.WriteUInt32LittleEndian(span[(at + 4)..], (uint)audio.Frequency);
            at += chunkBytes;
        }
        audio.Data.CopyTo(output, at);
        return Result<byte[]>.Ok(output);
    }
}
