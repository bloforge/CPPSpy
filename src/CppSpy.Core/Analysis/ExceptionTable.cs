using System.Buffers.Binary;

namespace CppSpy.Core.Analysis;

public static class ExceptionTable
{
    private const int MaxCallSites = 4096;

    public sealed record Region(ulong Start, ulong End, ulong Handler, bool IsCatch);

    public static IReadOnlyList<Region> Read(BinaryImage image, Function function)
    {
        var regions = new List<Region>();
        if (function.Lsda == 0 || image.VaddrToOffset(function.Lsda) is not { } offset) return regions;
        var raw = image.Raw;
        ulong position = offset;
        try
        {
            if (raw[position++] != 0xFF) return regions;
            if (raw[position++] != 0xFF) Uleb(raw, ref position);
            byte callSiteEncoding = raw[position++];
            ulong tableLength = Uleb(raw, ref position);
            ulong tableEnd = position + tableLength;
            if (tableEnd > (ulong)raw.Length) return regions;
            for (int guard = 0; position < tableEnd && guard < MaxCallSites; guard++)
            {
                if (ReadValue(raw, ref position, callSiteEncoding) is not { } start ||
                    ReadValue(raw, ref position, callSiteEncoding) is not { } length ||
                    ReadValue(raw, ref position, callSiteEncoding) is not { } landingPad) return Array.Empty<Region>();
                ulong action = Uleb(raw, ref position);
                if (landingPad == 0 || length == 0) continue;
                regions.Add(new Region(function.Addr + start, function.Addr + start + length, function.Addr + landingPad, action != 0));
            }
        }
        catch (Exception exception) when (exception is IndexOutOfRangeException or ArgumentOutOfRangeException or OverflowException)
        {
            return Array.Empty<Region>();
        }
        return regions;
    }

    private static ulong? ReadValue(byte[] raw, ref ulong position, byte encoding)
    {
        ulong value;
        switch (encoding & 0x0F)
        {
            case 0x01: return Uleb(raw, ref position);
            case 0x02 or 0x0A: value = BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan((int)position)); position += 2; return value;
            case 0x03 or 0x0B: value = BinaryPrimitives.ReadUInt32LittleEndian(raw.AsSpan((int)position)); position += 4; return value;
            case 0x04 or 0x0C: value = BinaryPrimitives.ReadUInt64LittleEndian(raw.AsSpan((int)position)); position += 8; return value;
            default: return null;
        }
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
}
