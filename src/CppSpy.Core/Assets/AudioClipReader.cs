using System.IO;

namespace CppSpy.Core.Assets;

public static class AudioClipReader
{
    public sealed record Info(
        string Name, int Channels, int Frequency, int BitsPerSample, float Length, int SubsoundIndex,
        int CompressionFormat, string Source, long Offset, long Size, byte[]? Inline);

    public sealed record Export(byte[] Bytes, string Extension, string? Note);

    private const int PcmCompression = 0;

    public static Result<Info> Read(SerializedFile file, SerializedObject obj)
    {
        var bytes = file.ObjectBytes(obj);
        return bytes.IsOk ? ParseFields(bytes.Value!, file.BigEndian) : Result<Info>.Fail(bytes.Error!);
    }

    internal static Result<Info> ParseFields(byte[] objectBytes, bool bigEndian)
    {
        try
        {
            var cursor = new ByteCursor(objectBytes, 0, objectBytes.Length, bigEndian);
            string name = cursor.ReadLengthPrefixedString();
            cursor.ReadInt32();
            int channels = cursor.ReadInt32();
            int frequency = cursor.ReadInt32();
            int bits = cursor.ReadInt32();
            float length = BitConverter.Int32BitsToSingle((int)cursor.ReadUInt32());
            cursor.ReadBool();
            cursor.Align4();
            int subsound = cursor.ReadInt32();
            cursor.ReadBool();
            cursor.ReadBool();
            cursor.ReadBool();
            cursor.Align4();
            string source = cursor.ReadLengthPrefixedString();
            long offset = cursor.ReadInt64();
            long size = cursor.ReadInt64();
            int compression = cursor.ReadInt32();
            byte[]? inline = null;
            if (source.Length == 0)
            {
                if (size < 0 || size > cursor.Remaining) return Result<Info>.Fail("inline audio data is out of range of its object");
                inline = cursor.ReadBytes(size);
            }
            return Result<Info>.Ok(new Info(name, channels, frequency, bits, length, subsound, compression, source, offset, size, inline));
        }
        catch (AssetFormatException exception)
        {
            return Result<Info>.Fail(exception.Message);
        }
    }

    public static Result<byte[]> Payload(Info info, IReadOnlyDictionary<string, StreamSource> streams)
    {
        if (info.Inline is { } inline) return Result<byte[]>.Ok(inline);
        return StreamSource.Read(streams, info.Source, info.Offset, info.Size, "audio");
    }

    public static Result<Export> ToExport(Info info, IReadOnlyDictionary<string, StreamSource> streams)
    {
        var payload = Payload(info, streams);
        if (!payload.IsOk) return Result<Export>.Fail(payload.Error!);
        byte[] data = payload.Value!;
        if (Fsb5.IsBank(data)) return FromBank(info, data);
        if (info.CompressionFormat != PcmCompression)
            return Result<Export>.Ok(new Export(data, ".bin", $"compression {info.CompressionFormat} is not decoded, so the raw data was written"));
        var wav = WaveWriter.Write(info.Channels, info.Frequency, info.BitsPerSample, false, data);
        return wav.IsOk ? Result<Export>.Ok(new Export(wav.Value!, ".wav", null)) : Result<Export>.Fail(wav.Error!);
    }

    public static Result<byte[]> ToWave(Info info, IReadOnlyDictionary<string, StreamSource> streams)
    {
        var export = ToExport(info, streams);
        if (!export.IsOk) return Result<byte[]>.Fail(export.Error!);
        return export.Value!.Extension switch
        {
            ".wav" => Result<byte[]>.Ok(export.Value.Bytes),
            ".ogg" => VorbisOgg.DecodeToWav(export.Value.Bytes),
            _ => Result<byte[]>.Fail(export.Value.Note ?? "this sound cannot be decoded"),
        };
    }

    private static Result<Export> FromBank(Info info, byte[] data)
    {
        var parsed = Fsb5.Parse(data);
        if (!parsed.IsOk) return Result<Export>.Fail(parsed.Error!);
        var bank = parsed.Value!;
        if (bank.Samples.Count == 0) return Result<Export>.Fail("fsb5 bank has no samples");
        int index = info.SubsoundIndex >= 0 && info.SubsoundIndex < bank.Samples.Count ? info.SubsoundIndex : 0;
        var sample = bank.Samples[index];
        int width;
        bool isFloat = false;
        switch (bank.Format)
        {
            case Fsb5.Format.Pcm8: width = 8; break;
            case Fsb5.Format.Pcm16: width = 16; break;
            case Fsb5.Format.Pcm24: width = 24; break;
            case Fsb5.Format.Pcm32: width = 32; break;
            case Fsb5.Format.PcmFloat: width = 32; isFloat = true; break;
            case Fsb5.Format.Vorbis: return VorbisExport(data, sample);
            case Fsb5.Format.ImaAdpcm: return Decoded(AdpcmImaDecoder.DecodeToWav(sample.Data, sample.Channels, sample.Frequency, (int)Math.Min(sample.Frames, int.MaxValue)), ".wav", data);
            case Fsb5.Format.Mpeg: return Decoded(FsbMpegCleaner.Clean(sample.Data, sample.Channels), ".mp3", data);
            default:
                return Result<Export>.Ok(new Export(data, ".fsb",
                    $"{Fsb5.Describe(bank.Format)} audio is not decoded here. The fsb bank was written as it is; open it with another tool, such as fsbext or vgmstream"));
        }
        long wanted = sample.Frames * sample.Channels * (width / 8);
        int length = (int)Math.Min(wanted, sample.Data.Length);
        var wav = WaveWriter.Write(sample.Channels, sample.Frequency, width, isFloat, sample.Data.AsSpan(0, length));
        return wav.IsOk ? Result<Export>.Ok(new Export(wav.Value!, ".wav", null)) : Result<Export>.Fail(wav.Error!);
    }

    private static Result<Export> Decoded(Result<byte[]> decoded, string extension, byte[] bank) =>
        decoded.IsOk ? Result<Export>.Ok(new Export(decoded.Value!, extension, null)) : Result<Export>.Ok(new Export(bank, ".fsb", $"{decoded.Error}. The fsb bank was written as it is"));

    private static Result<Export> VorbisExport(byte[] bank, Fsb5.Sample sample)
    {
        var ogg = FsbVorbisOgg.Build(sample);
        if (ogg.IsOk) return Result<Export>.Ok(new Export(ogg.Value!, ".ogg", null));
        return Result<Export>.Ok(new Export(bank, ".fsb",
            $"vorbis audio could not be rebuilt as ogg ({ogg.Error}). The fsb bank was written as it is"));
    }
}
