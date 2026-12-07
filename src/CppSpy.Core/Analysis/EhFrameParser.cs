using System.Buffers.Binary;

namespace CppSpy.Core.Analysis;

public static class EhFrameParser
{
    private const int MaxRecords = 4_000_000;

    private readonly record struct Cie(byte FdeEncoding, byte LsdaEncoding, bool HasAugmentationData);

    public static List<(ulong Start, ulong Size, ulong Lsda)> Parse(BinaryImage image)
    {
        var result = new List<(ulong, ulong, ulong)>();
        var section = image.Sections.FirstOrDefault(s => s.Name == ".eh_frame" && s.HasFileData && s.Size >= 8);
        if (section is null || section.Offset >= (ulong)image.Raw.Length) return result;

        ulong end = Math.Min(section.Offset + section.Size, (ulong)image.Raw.Length);
        var raw = image.Raw;
        var cieByOffset = new Dictionary<ulong, Cie>();
        ulong position = section.Offset;

        try
        {
            for (int guard = 0; position + 4 <= end && guard < MaxRecords; guard++)
            {
                ulong recordStart = position;
                ulong length = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan((int)position));
                position += 4;
                if (length == 0) break;
                if (length == 0xFFFFFFFF)
                {
                    if (position + 8 > end) break;
                    length = BinaryPrimitives.ReadUInt64LittleEndian(raw.AsSpan((int)position));
                    position += 8;
                }
                ulong bodyStart = position, next = position + length;
                if (next > end || next < position) break;
                position = next;

                try
                {
                    ParseRecord(raw, recordStart, bodyStart, next, end, section, cieByOffset, result);
                }
                catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException)
                {
                }
            }
        }
        catch (Exception exception) when (exception is ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
        }
        return result;
    }

    private static void ParseRecord(byte[] raw, ulong recordStart, ulong bodyStart, ulong next, ulong end, Section section,
        Dictionary<ulong, Cie> cieByOffset, List<(ulong Start, ulong Size, ulong Lsda)> result)
    {
        uint identifier = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan((int)bodyStart));
        if (identifier == 0)
        {
            cieByOffset[recordStart] = ParseCie(raw, bodyStart + 4, next);
            return;
        }

        ulong cieOffset = bodyStart - identifier;
        if (!cieByOffset.TryGetValue(cieOffset, out var cie))
        {
            cie = ParseCieAt(raw, cieOffset, end);
            cieByOffset[cieOffset] = cie;
        }
        ulong field = bodyStart + 4;
        if (ReadEncoded(raw, ref field, cie.FdeEncoding, section, out ulong start) &&
            ReadEncoded(raw, ref field, (byte)(cie.FdeEncoding & 0x0F), section, out ulong range) && range > 0)
            result.Add((start, range, ReadLsda(raw, field, next, cie, section)));
    }

    private static ulong ReadLsda(byte[] raw, ulong position, ulong end, Cie cie, Section section)
    {
        if (!cie.HasAugmentationData || cie.LsdaEncoding == 0xFF) return 0;
        ulong augmentationLength = Uleb(raw, ref position);
        if (augmentationLength == 0 || position + augmentationLength > end) return 0;
        return ReadEncoded(raw, ref position, cie.LsdaEncoding, section, out ulong lsda) ? lsda : 0;
    }

    private static Cie ParseCieAt(byte[] raw, ulong offset, ulong end)
    {
        var fallback = new Cie(0x1B, 0xFF, false);
        if (offset + 8 > end) return fallback;
        ulong length = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan((int)offset));
        ulong body = offset + 4;
        return length == 0 || length == 0xFFFFFFFF ? fallback : ParseCie(raw, body + 4, Math.Min(body + length, end));
    }

    private static Cie ParseCie(byte[] raw, ulong position, ulong end)
    {
        var none = new Cie(0x00, 0xFF, false);
        if (position >= end) return none;
        byte version = raw[position++];
        int augmentationStart = (int)position;
        while (position < end && raw[position] != 0) position++;
        string augmentation = System.Text.Encoding.ASCII.GetString(raw, augmentationStart, (int)position - augmentationStart);
        position++;
        if (augmentation.StartsWith("eh", StringComparison.Ordinal)) position += 8;
        Uleb(raw, ref position);
        Sleb(raw, ref position);
        if (version == 1) position++; else Uleb(raw, ref position);
        if (!augmentation.StartsWith('z')) return none;

        ulong augmentationLength = Uleb(raw, ref position);
        ulong augmentationEnd = position + augmentationLength;
        byte fdeEncoding = 0x00, lsdaEncoding = 0xFF;
        foreach (char character in augmentation.AsSpan(1))
        {
            if (position >= augmentationEnd) break;
            switch (character)
            {
                case 'R': fdeEncoding = raw[position++]; break;
                case 'L': lsdaEncoding = raw[position++]; break;
                case 'P':
                    {
                        byte encoding = raw[position++];
                        position += (ulong)EncodedSize(encoding);
                        break;
                    }
                default: break;
            }
        }
        return new Cie(fdeEncoding, lsdaEncoding, true);
    }

    private static int EncodedSize(byte encoding) => (encoding & 0x0F) switch
    {
        0x00 or 0x04 or 0x0C => 8,
        0x02 or 0x0A => 2,
        0x03 or 0x0B => 4,
        _ => 4,
    };

    private static bool ReadEncoded(byte[] raw, ref ulong position, byte encoding, Section section, out ulong value)
    {
        value = 0;
        if (encoding == 0xFF) return false;
        ulong fieldOffset = position;
        long decoded;
        switch (encoding & 0x0F)
        {
            case 0x00 or 0x04: decoded = (long)BinaryPrimitives.ReadUInt64LittleEndian(raw.AsSpan((int)position)); position += 8; break;
            case 0x0C: decoded = BinaryPrimitives.ReadInt64LittleEndian(raw.AsSpan((int)position)); position += 8; break;
            case 0x02: decoded = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan((int)position)); position += 2; break;
            case 0x0A: decoded = BinaryPrimitives.ReadInt16LittleEndian(raw.AsSpan((int)position)); position += 2; break;
            case 0x03: decoded = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan((int)position)); position += 4; break;
            case 0x0B: decoded = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan((int)position)); position += 4; break;
            case 0x01: decoded = (long)Uleb(raw, ref position); break;
            case 0x09: decoded = Sleb(raw, ref position); break;
            default: return false;
        }

        if ((encoding & 0x70) == 0x10)
        {
            ulong fieldAddress = section.Addr + (fieldOffset - section.Offset);
            decoded += (long)fieldAddress;
        }
        value = (ulong)decoded;
        return true;
    }

    private static ulong Uleb(byte[] raw, ref ulong position)
    {
        ulong result = 0;
        int shift = 0;
        while (true)
        {
            byte currentByte = raw[position++];
            if (shift < 64) result |= (ulong)(currentByte & 0x7F) << shift;
            shift += 7;
            if ((currentByte & 0x80) == 0) return result;
            if (shift > 70) throw new ArgumentOutOfRangeException(nameof(raw), $"overlong LEB128 at {position}");
        }
    }

    private static long Sleb(byte[] raw, ref ulong position)
    {
        long result = 0;
        int shift = 0;
        byte currentByte;
        do
        {
            currentByte = raw[position++];
            if (shift < 64) result |= (long)(currentByte & 0x7F) << shift;
            shift += 7;
            if (shift > 70) throw new ArgumentOutOfRangeException(nameof(raw), $"overlong LEB128 at {position}");
        } while ((currentByte & 0x80) != 0);
        if (shift < 64 && (currentByte & 0x40) != 0) result |= -1L << shift;
        return result;
    }
}
