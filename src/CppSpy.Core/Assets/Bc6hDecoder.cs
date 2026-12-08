namespace CppSpy.Core.Assets;

internal static class Bc6hDecoder
{
    private const int BlockBytes = 16;

    private static readonly int[][] Weights =
    [
        [0, 21, 43, 64],
        [0, 9, 18, 27, 37, 46, 55, 64],
        [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64],
    ];

    private static readonly ushort[] PartitionTwo =
    [
        0xcccc, 0x8888, 0xeeee, 0xecc8, 0xc880, 0xfeec, 0xfec8, 0xec80,
        0xc800, 0xffec, 0xfe80, 0xe800, 0xffe8, 0xff00, 0xfff0, 0xf000,
        0xf710, 0x008e, 0x7100, 0x08ce, 0x008c, 0x7310, 0x3100, 0x8cce,
        0x088c, 0x3110, 0x6666, 0x366c, 0x17e8, 0x0ff0, 0x718e, 0x399c,
        0xaaaa, 0xf0f0, 0x5a5a, 0x33cc, 0x3c3c, 0x55aa, 0x9696, 0xa55a,
        0x73ce, 0x13c8, 0x324c, 0x3bdc, 0x6996, 0xc33c, 0x9966, 0x0660,
        0x0272, 0x04e4, 0x4e40, 0x2720, 0xc936, 0x936c, 0x39c6, 0x639c,
        0x9336, 0x9cc6, 0x817e, 0xe718, 0xccf0, 0x0fcc, 0x7744, 0xee22,
    ];

    private static readonly byte[] AnchorTwo =
    [
        15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
        15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
        15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6,
        6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
    ];

    private readonly record struct Mode(int Transformed, int PartitionBits, int EndpointBits, int Delta0, int Delta1, int Delta2);

    private static readonly Mode[] Modes =
    [
        new(1, 5, 10, 5, 5, 5),
        new(1, 5, 7, 6, 6, 6),
        new(1, 5, 11, 5, 4, 4),
        new(0, 0, 10, 10, 10, 10),
        new(0, 0, 0, 0, 0, 0),
        new(0, 0, 0, 0, 0, 0),
        new(1, 5, 11, 4, 5, 4),
        new(1, 0, 11, 9, 9, 9),
        new(0, 0, 0, 0, 0, 0),
        new(0, 0, 0, 0, 0, 0),
        new(1, 5, 11, 4, 4, 5),
        new(1, 0, 12, 8, 8, 8),
        new(0, 0, 0, 0, 0, 0),
        new(0, 0, 0, 0, 0, 0),
        new(1, 5, 9, 5, 5, 5),
        new(1, 0, 16, 4, 4, 4),
        new(0, 0, 0, 0, 0, 0),
        new(0, 0, 0, 0, 0, 0),
        new(1, 5, 8, 6, 5, 5),
        new(0, 0, 0, 0, 0, 0),
        new(0, 0, 0, 0, 0, 0),
        new(0, 0, 0, 0, 0, 0),
        new(1, 5, 8, 5, 6, 5),
        new(0, 0, 0, 0, 0, 0),
        new(0, 0, 0, 0, 0, 0),
        new(0, 0, 0, 0, 0, 0),
        new(1, 5, 8, 5, 5, 6),
        new(0, 0, 0, 0, 0, 0),
        new(0, 0, 0, 0, 0, 0),
        new(0, 0, 0, 0, 0, 0),
        new(0, 5, 6, 6, 6, 6),
        new(0, 0, 0, 0, 0, 0),
    ];

    public static Result<byte[]> Unsigned(int width, int height, ReadOnlySpan<byte> data, float exposure = 1f) =>
        BcDecoder.Decode(width, height, data, BlockBytes, (block, tile) => DecodeBlock(block, tile, false, exposure));

    public static Result<byte[]> Signed(int width, int height, ReadOnlySpan<byte> data, float exposure = 1f) =>
        BcDecoder.Decode(width, height, data, BlockBytes, (block, tile) => DecodeBlock(block, tile, true, exposure));

    private static void DecodeBlock(ReadOnlySpan<byte> block, Span<byte> tile, bool signed, float exposure)
    {
        int position = 0;
        int mode = Bits(block, ref position, 2);
        Span<int> epR = stackalloc int[4];
        Span<int> epG = stackalloc int[4];
        Span<int> epB = stackalloc int[4];
        if ((mode & 2) != 0)
        {
            mode |= Bits(block, ref position, 3) << 2;
            if (Modes[mode].EndpointBits == 0)
            {
                tile.Clear();
                return;
            }
            ReadFiveBitModes(block, ref position, mode, epR, epG, epB);
        }
        else
        {
            ReadTwoBitModes(block, ref position, mode, epR, epG, epB);
        }

        var info = Modes[mode];
        int bits = info.EndpointBits;
        int subsets = info.PartitionBits != 0 ? 2 : 1;
        if (signed)
        {
            epR[0] = SignExtend(epR[0], bits);
            epG[0] = SignExtend(epG[0], bits);
            epB[0] = SignExtend(epB[0], bits);
        }
        for (int i = 1; i < subsets * 2; i++)
        {
            if (signed || info.Transformed != 0)
            {
                epR[i] = SignExtend(epR[i], info.Delta0);
                epG[i] = SignExtend(epG[i], info.Delta1);
                epB[i] = SignExtend(epB[i], info.Delta2);
            }
            if (info.Transformed != 0)
            {
                int mask = (1 << bits) - 1;
                epR[i] = (epR[i] + epR[0]) & mask;
                epG[i] = (epG[i] + epG[0]) & mask;
                epB[i] = (epB[i] + epB[0]) & mask;
                if (signed && bits >= 16)
                {
                    epR[i] = SignExtend(epR[i], bits);
                    epG[i] = SignExtend(epG[i], bits);
                    epB[i] = SignExtend(epB[i], bits);
                }
            }
        }
        for (int i = 0; i < subsets * 2; i++)
        {
            epR[i] = Unquantize(epR[i], signed, bits);
            epG[i] = Unquantize(epG[i], signed, bits);
            epB[i] = Unquantize(epB[i], signed, bits);
        }

        int partition = info.PartitionBits != 0 ? Bits(block, ref position, 5) : 0;
        int indexBits = info.PartitionBits != 0 ? 3 : 4;
        for (int idx = 0; idx < 16; idx++)
        {
            int subset = 0;
            int anchor = 0;
            if (info.PartitionBits != 0)
            {
                subset = PartitionTwo[partition] >> idx & 1;
                anchor = subset != 0 ? AnchorTwo[partition] : 0;
            }
            int count = indexBits - (idx == anchor ? 1 : 0);
            int weight = Weights[indexBits - 2][Bits(block, ref position, count)];
            int first = subset * 2;
            int second = first + 1;
            int r = Finish(Interpolate(epR[first], epR[second], weight), signed);
            int g = Finish(Interpolate(epG[first], epG[second], weight), signed);
            int b = Finish(Interpolate(epB[first], epB[second], weight), signed);
            tile[idx * 4] = ToByte(r, exposure);
            tile[idx * 4 + 1] = ToByte(g, exposure);
            tile[idx * 4 + 2] = ToByte(b, exposure);
            tile[idx * 4 + 3] = 255;
        }
    }

    private static int Interpolate(int first, int second, int weight) => (first * (64 - weight) + second * weight + 32) >> 6;

    private static int Unquantize(int value, bool signed, int bits)
    {
        if (signed)
        {
            if (bits >= 16) return value;
            if (value == 0) return 0;
            int magnitude = Math.Abs(value);
            int result = magnitude >= (1 << (bits - 1)) - 1
                ? 0x7FFF
                : ((magnitude << 15) + 0x4000) >> (bits - 1);
            return value < 0 ? -result : result;
        }
        if (bits >= 15) return value;
        if (value == 0) return 0;
        if (value == (1 << bits) - 1) return 0xFFFF;
        return ((value << 15) + 0x4000) >> (bits - 1);
    }

    private static int Finish(int value, bool signed)
    {
        if (!signed) return (value * 31) >> 6;
        int magnitude = (Math.Abs(value) * 31) >> 5;
        return value < 0 ? magnitude | 0x8000 : magnitude;
    }

    private static byte ToByte(int halfBits, float exposure)
    {
        float value = (float)BitConverter.UInt16BitsToHalf((ushort)halfBits);
        return float.IsNaN(value) ? (byte)0 : (byte)MathF.Round(Math.Clamp(value * exposure, 0f, 1f) * 255f);
    }

    private static int SignExtend(int value, int bits)
    {
        if (bits <= 0) return 0;
        int mask = 1 << (bits - 1);
        return ((value & ((1 << bits) - 1)) ^ mask) - mask;
    }

    private static void ReadFiveBitModes(ReadOnlySpan<byte> block, ref int position, int mode, Span<int> epR, Span<int> epG, Span<int> epB)
    {
        switch (mode)
        {
            case 2:
                epR[0] |= Bits(block, ref position, 10) << 0;
                epG[0] |= Bits(block, ref position, 10) << 0;
                epB[0] |= Bits(block, ref position, 10) << 0;
                epR[1] |= Bits(block, ref position, 5) << 0;
                epR[0] |= Bits(block, ref position, 1) << 10;
                epG[2] |= Bits(block, ref position, 4) << 0;
                epG[1] |= Bits(block, ref position, 4) << 0;
                epG[0] |= Bits(block, ref position, 1) << 10;
                epB[3] |= Bits(block, ref position, 1) << 0;
                epG[3] |= Bits(block, ref position, 4) << 0;
                epB[1] |= Bits(block, ref position, 4) << 0;
                epB[0] |= Bits(block, ref position, 1) << 10;
                epB[3] |= Bits(block, ref position, 1) << 1;
                epB[2] |= Bits(block, ref position, 4) << 0;
                epR[2] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 2;
                epR[3] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 3;
                break;
            case 3:
                epR[0] |= Bits(block, ref position, 10) << 0;
                epG[0] |= Bits(block, ref position, 10) << 0;
                epB[0] |= Bits(block, ref position, 10) << 0;
                epR[1] |= Bits(block, ref position, 10) << 0;
                epG[1] |= Bits(block, ref position, 10) << 0;
                epB[1] |= Bits(block, ref position, 10) << 0;
                break;
            case 6:
                epR[0] |= Bits(block, ref position, 10) << 0;
                epG[0] |= Bits(block, ref position, 10) << 0;
                epB[0] |= Bits(block, ref position, 10) << 0;
                epR[1] |= Bits(block, ref position, 4) << 0;
                epR[0] |= Bits(block, ref position, 1) << 10;
                epG[3] |= Bits(block, ref position, 1) << 4;
                epG[2] |= Bits(block, ref position, 4) << 0;
                epG[1] |= Bits(block, ref position, 5) << 0;
                epG[0] |= Bits(block, ref position, 1) << 10;
                epG[3] |= Bits(block, ref position, 4) << 0;
                epB[1] |= Bits(block, ref position, 4) << 0;
                epB[0] |= Bits(block, ref position, 1) << 10;
                epB[3] |= Bits(block, ref position, 1) << 1;
                epB[2] |= Bits(block, ref position, 4) << 0;
                epR[2] |= Bits(block, ref position, 4) << 0;
                epB[3] |= Bits(block, ref position, 1) << 0;
                epB[3] |= Bits(block, ref position, 1) << 2;
                epR[3] |= Bits(block, ref position, 4) << 0;
                epG[2] |= Bits(block, ref position, 1) << 4;
                epB[3] |= Bits(block, ref position, 1) << 3;
                break;
            case 7:
                epR[0] |= Bits(block, ref position, 10) << 0;
                epG[0] |= Bits(block, ref position, 10) << 0;
                epB[0] |= Bits(block, ref position, 10) << 0;
                epR[1] |= Bits(block, ref position, 9) << 0;
                epR[0] |= Bits(block, ref position, 1) << 10;
                epG[1] |= Bits(block, ref position, 9) << 0;
                epG[0] |= Bits(block, ref position, 1) << 10;
                epB[1] |= Bits(block, ref position, 9) << 0;
                epB[0] |= Bits(block, ref position, 1) << 10;
                break;
            case 10:
                epR[0] |= Bits(block, ref position, 10) << 0;
                epG[0] |= Bits(block, ref position, 10) << 0;
                epB[0] |= Bits(block, ref position, 10) << 0;
                epR[1] |= Bits(block, ref position, 4) << 0;
                epR[0] |= Bits(block, ref position, 1) << 10;
                epB[2] |= Bits(block, ref position, 1) << 4;
                epG[2] |= Bits(block, ref position, 4) << 0;
                epG[1] |= Bits(block, ref position, 4) << 0;
                epG[0] |= Bits(block, ref position, 1) << 10;
                epB[3] |= Bits(block, ref position, 1) << 0;
                epG[3] |= Bits(block, ref position, 4) << 0;
                epB[1] |= Bits(block, ref position, 5) << 0;
                epB[0] |= Bits(block, ref position, 1) << 10;
                epB[2] |= Bits(block, ref position, 4) << 0;
                epR[2] |= Bits(block, ref position, 4) << 0;
                epB[3] |= Bits(block, ref position, 1) << 1;
                epB[3] |= Bits(block, ref position, 1) << 2;
                epR[3] |= Bits(block, ref position, 4) << 0;
                epB[3] |= Bits(block, ref position, 1) << 4;
                epB[3] |= Bits(block, ref position, 1) << 3;
                break;
            case 11:
                epR[0] |= Bits(block, ref position, 10) << 0;
                epG[0] |= Bits(block, ref position, 10) << 0;
                epB[0] |= Bits(block, ref position, 10) << 0;
                epR[1] |= Bits(block, ref position, 8) << 0;
                epR[0] |= Bits(block, ref position, 1) << 11;
                epR[0] |= Bits(block, ref position, 1) << 10;
                epG[1] |= Bits(block, ref position, 8) << 0;
                epG[0] |= Bits(block, ref position, 1) << 11;
                epG[0] |= Bits(block, ref position, 1) << 10;
                epB[1] |= Bits(block, ref position, 8) << 0;
                epB[0] |= Bits(block, ref position, 1) << 11;
                epB[0] |= Bits(block, ref position, 1) << 10;
                break;
            case 14:
                epR[0] |= Bits(block, ref position, 9) << 0;
                epB[2] |= Bits(block, ref position, 1) << 4;
                epG[0] |= Bits(block, ref position, 9) << 0;
                epG[2] |= Bits(block, ref position, 1) << 4;
                epB[0] |= Bits(block, ref position, 9) << 0;
                epB[3] |= Bits(block, ref position, 1) << 4;
                epR[1] |= Bits(block, ref position, 5) << 0;
                epG[3] |= Bits(block, ref position, 1) << 4;
                epG[2] |= Bits(block, ref position, 4) << 0;
                epG[1] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 0;
                epG[3] |= Bits(block, ref position, 4) << 0;
                epB[1] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 1;
                epB[2] |= Bits(block, ref position, 4) << 0;
                epR[2] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 2;
                epR[3] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 3;
                break;
            case 15:
                epR[0] |= Bits(block, ref position, 10) << 0;
                epG[0] |= Bits(block, ref position, 10) << 0;
                epB[0] |= Bits(block, ref position, 10) << 0;
                epR[1] |= Bits(block, ref position, 4) << 0;
                epR[0] |= Bits(block, ref position, 1) << 15;
                epR[0] |= Bits(block, ref position, 1) << 14;
                epR[0] |= Bits(block, ref position, 1) << 13;
                epR[0] |= Bits(block, ref position, 1) << 12;
                epR[0] |= Bits(block, ref position, 1) << 11;
                epR[0] |= Bits(block, ref position, 1) << 10;
                epG[1] |= Bits(block, ref position, 4) << 0;
                epG[0] |= Bits(block, ref position, 1) << 15;
                epG[0] |= Bits(block, ref position, 1) << 14;
                epG[0] |= Bits(block, ref position, 1) << 13;
                epG[0] |= Bits(block, ref position, 1) << 12;
                epG[0] |= Bits(block, ref position, 1) << 11;
                epG[0] |= Bits(block, ref position, 1) << 10;
                epB[1] |= Bits(block, ref position, 4) << 0;
                epB[0] |= Bits(block, ref position, 1) << 15;
                epB[0] |= Bits(block, ref position, 1) << 14;
                epB[0] |= Bits(block, ref position, 1) << 13;
                epB[0] |= Bits(block, ref position, 1) << 12;
                epB[0] |= Bits(block, ref position, 1) << 11;
                epB[0] |= Bits(block, ref position, 1) << 10;
                break;
            case 18:
                epR[0] |= Bits(block, ref position, 8) << 0;
                epG[3] |= Bits(block, ref position, 1) << 4;
                epB[2] |= Bits(block, ref position, 1) << 4;
                epG[0] |= Bits(block, ref position, 8) << 0;
                epB[3] |= Bits(block, ref position, 1) << 2;
                epG[2] |= Bits(block, ref position, 1) << 4;
                epB[0] |= Bits(block, ref position, 8) << 0;
                epB[3] |= Bits(block, ref position, 1) << 3;
                epB[3] |= Bits(block, ref position, 1) << 4;
                epR[1] |= Bits(block, ref position, 6) << 0;
                epG[2] |= Bits(block, ref position, 4) << 0;
                epG[1] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 0;
                epG[3] |= Bits(block, ref position, 4) << 0;
                epB[1] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 1;
                epB[2] |= Bits(block, ref position, 4) << 0;
                epR[2] |= Bits(block, ref position, 6) << 0;
                epR[3] |= Bits(block, ref position, 6) << 0;
                break;
            case 22:
                epR[0] |= Bits(block, ref position, 8) << 0;
                epB[3] |= Bits(block, ref position, 1) << 0;
                epB[2] |= Bits(block, ref position, 1) << 4;
                epG[0] |= Bits(block, ref position, 8) << 0;
                epG[2] |= Bits(block, ref position, 1) << 5;
                epG[2] |= Bits(block, ref position, 1) << 4;
                epB[0] |= Bits(block, ref position, 8) << 0;
                epG[3] |= Bits(block, ref position, 1) << 5;
                epB[3] |= Bits(block, ref position, 1) << 4;
                epR[1] |= Bits(block, ref position, 5) << 0;
                epG[3] |= Bits(block, ref position, 1) << 4;
                epG[2] |= Bits(block, ref position, 4) << 0;
                epG[1] |= Bits(block, ref position, 6) << 0;
                epG[3] |= Bits(block, ref position, 4) << 0;
                epB[1] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 1;
                epB[2] |= Bits(block, ref position, 4) << 0;
                epR[2] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 2;
                epR[3] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 3;
                break;
            case 26:
                epR[0] |= Bits(block, ref position, 8) << 0;
                epB[3] |= Bits(block, ref position, 1) << 1;
                epB[2] |= Bits(block, ref position, 1) << 4;
                epG[0] |= Bits(block, ref position, 8) << 0;
                epB[2] |= Bits(block, ref position, 1) << 5;
                epG[2] |= Bits(block, ref position, 1) << 4;
                epB[0] |= Bits(block, ref position, 8) << 0;
                epB[3] |= Bits(block, ref position, 1) << 5;
                epB[3] |= Bits(block, ref position, 1) << 4;
                epR[1] |= Bits(block, ref position, 5) << 0;
                epG[3] |= Bits(block, ref position, 1) << 4;
                epG[2] |= Bits(block, ref position, 4) << 0;
                epG[1] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 0;
                epG[3] |= Bits(block, ref position, 4) << 0;
                epB[1] |= Bits(block, ref position, 6) << 0;
                epB[2] |= Bits(block, ref position, 4) << 0;
                epR[2] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 2;
                epR[3] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 3;
                break;
            case 30:
                epR[0] |= Bits(block, ref position, 6) << 0;
                epG[3] |= Bits(block, ref position, 1) << 4;
                epB[3] |= Bits(block, ref position, 1) << 0;
                epB[3] |= Bits(block, ref position, 1) << 1;
                epB[2] |= Bits(block, ref position, 1) << 4;
                epG[0] |= Bits(block, ref position, 6) << 0;
                epG[2] |= Bits(block, ref position, 1) << 5;
                epB[2] |= Bits(block, ref position, 1) << 5;
                epB[3] |= Bits(block, ref position, 1) << 2;
                epG[2] |= Bits(block, ref position, 1) << 4;
                epB[0] |= Bits(block, ref position, 6) << 0;
                epG[3] |= Bits(block, ref position, 1) << 5;
                epB[3] |= Bits(block, ref position, 1) << 3;
                epB[3] |= Bits(block, ref position, 1) << 5;
                epB[3] |= Bits(block, ref position, 1) << 4;
                epR[1] |= Bits(block, ref position, 6) << 0;
                epG[2] |= Bits(block, ref position, 4) << 0;
                epG[1] |= Bits(block, ref position, 6) << 0;
                epG[3] |= Bits(block, ref position, 4) << 0;
                epB[1] |= Bits(block, ref position, 6) << 0;
                epB[2] |= Bits(block, ref position, 4) << 0;
                epR[2] |= Bits(block, ref position, 6) << 0;
                epR[3] |= Bits(block, ref position, 6) << 0;
                break;
            default:
                break;
        }
    }

    private static void ReadTwoBitModes(ReadOnlySpan<byte> block, ref int position, int mode, Span<int> epR, Span<int> epG, Span<int> epB)
    {
        switch (mode)
        {
            case 0:
                epG[2] |= Bits(block, ref position, 1) << 4;
                epB[2] |= Bits(block, ref position, 1) << 4;
                epB[3] |= Bits(block, ref position, 1) << 4;
                epR[0] |= Bits(block, ref position, 10) << 0;
                epG[0] |= Bits(block, ref position, 10) << 0;
                epB[0] |= Bits(block, ref position, 10) << 0;
                epR[1] |= Bits(block, ref position, 5) << 0;
                epG[3] |= Bits(block, ref position, 1) << 4;
                epG[2] |= Bits(block, ref position, 4) << 0;
                epG[1] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 0;
                epG[3] |= Bits(block, ref position, 4) << 0;
                epB[1] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 1;
                epB[2] |= Bits(block, ref position, 4) << 0;
                epR[2] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 2;
                epR[3] |= Bits(block, ref position, 5) << 0;
                epB[3] |= Bits(block, ref position, 1) << 3;
                break;
            case 1:
                epG[2] |= Bits(block, ref position, 1) << 5;
                epG[3] |= Bits(block, ref position, 1) << 4;
                epG[3] |= Bits(block, ref position, 1) << 5;
                epR[0] |= Bits(block, ref position, 7) << 0;
                epB[3] |= Bits(block, ref position, 1) << 0;
                epB[3] |= Bits(block, ref position, 1) << 1;
                epB[2] |= Bits(block, ref position, 1) << 4;
                epG[0] |= Bits(block, ref position, 7) << 0;
                epB[2] |= Bits(block, ref position, 1) << 5;
                epB[3] |= Bits(block, ref position, 1) << 2;
                epG[2] |= Bits(block, ref position, 1) << 4;
                epB[0] |= Bits(block, ref position, 7) << 0;
                epB[3] |= Bits(block, ref position, 1) << 3;
                epB[3] |= Bits(block, ref position, 1) << 5;
                epB[3] |= Bits(block, ref position, 1) << 4;
                epR[1] |= Bits(block, ref position, 6) << 0;
                epG[2] |= Bits(block, ref position, 4) << 0;
                epG[1] |= Bits(block, ref position, 6) << 0;
                epG[3] |= Bits(block, ref position, 4) << 0;
                epB[1] |= Bits(block, ref position, 6) << 0;
                epB[2] |= Bits(block, ref position, 4) << 0;
                epR[2] |= Bits(block, ref position, 6) << 0;
                epR[3] |= Bits(block, ref position, 6) << 0;
                break;
            default:
                break;
        }
    }

    private static int Bits(ReadOnlySpan<byte> block, ref int position, int count)
    {
        int value = 0;
        for (int i = 0; i < count; i++) value |= (block[(position + i) >> 3] >> ((position + i) & 7) & 1) << i;
        position += count;
        return value;
    }
}
