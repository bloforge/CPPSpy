namespace CppSpy.Core.Assets;

internal static class Bc7Decoder
{
    private const int BlockBytes = 16;

    internal static readonly int[][] Weights =
    [
        [0, 21, 43, 64],
        [0, 9, 18, 27, 37, 46, 55, 64],
        [0, 4, 9, 13, 17, 21, 26, 30, 34, 38, 43, 47, 51, 55, 60, 64],
    ];

    private static readonly Mode[] Modes =
    [
        new(3, 4, 0, 0, 4, 0, 1, 0, 3, 0),
        new(2, 6, 0, 0, 6, 0, 0, 1, 3, 0),
        new(3, 6, 0, 0, 5, 0, 0, 0, 2, 0),
        new(2, 6, 0, 0, 7, 0, 1, 0, 2, 0),
        new(1, 0, 2, 1, 5, 6, 0, 0, 2, 3),
        new(1, 0, 2, 0, 7, 8, 0, 0, 2, 2),
        new(1, 0, 0, 0, 7, 7, 1, 0, 4, 0),
        new(2, 6, 0, 0, 5, 5, 1, 0, 2, 0),
    ];

    internal static readonly ushort[] PartitionTwo =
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

    private static readonly uint[] PartitionThree =
    [
        0xaa685050u, 0x6a5a5040u, 0x5a5a4200u, 0x5450a0a8u,
        0xa5a50000u, 0xa0a05050u, 0x5555a0a0u, 0x5a5a5050u,
        0xaa550000u, 0xaa555500u, 0xaaaa5500u, 0x90909090u,
        0x94949494u, 0xa4a4a4a4u, 0xa9a59450u, 0x2a0a4250u,
        0xa5945040u, 0x0a425054u, 0xa5a5a500u, 0x55a0a0a0u,
        0xa8a85454u, 0x6a6a4040u, 0xa4a45000u, 0x1a1a0500u,
        0x0050a4a4u, 0xaaa59090u, 0x14696914u, 0x69691400u,
        0xa08585a0u, 0xaa821414u, 0x50a4a450u, 0x6a5a0200u,
        0xa9a58000u, 0x5090a0a8u, 0xa8a09050u, 0x24242424u,
        0x00aa5500u, 0x24924924u, 0x24499224u, 0x50a50a50u,
        0x500aa550u, 0xaaaa4444u, 0x66660000u, 0xa5a0a5a0u,
        0x50a050a0u, 0x69286928u, 0x44aaaa44u, 0x66666600u,
        0xaa444444u, 0x54a854a8u, 0x95809580u, 0x96969600u,
        0xa85454a8u, 0x80959580u, 0xaa141414u, 0x96960000u,
        0xaaaa1414u, 0xa05050a0u, 0xa0a5a5a0u, 0x96000000u,
        0x40804080u, 0xa9a8a9a8u, 0xaaaaaa44u, 0x2a4a5254u,
    ];

    internal static readonly byte[] AnchorTwo =
    [
        15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15,
        15, 2, 8, 2, 2, 8, 8, 15, 2, 8, 2, 2, 8, 8, 2, 2,
        15, 15, 6, 8, 2, 8, 15, 15, 2, 8, 2, 2, 2, 15, 15, 6,
        6, 2, 6, 8, 15, 15, 2, 2, 15, 15, 15, 15, 15, 2, 2, 15,
    ];

    private static readonly byte[][] AnchorThree =
    [
        [
            3, 3, 15, 15, 8, 3, 15, 15, 8, 8, 6, 6, 6, 5, 3, 3,
            3, 3, 8, 15, 3, 3, 6, 10, 5, 8, 8, 6, 8, 5, 15, 15,
            8, 15, 3, 5, 6, 10, 8, 15, 15, 3, 15, 5, 15, 15, 15, 15,
            3, 15, 5, 5, 5, 8, 5, 10, 5, 10, 8, 13, 15, 12, 3, 3,
        ],
        [
            15, 8, 8, 3, 15, 15, 3, 8, 15, 15, 15, 15, 15, 15, 15, 8,
            15, 8, 15, 3, 15, 8, 15, 8, 3, 15, 6, 10, 15, 15, 10, 8,
            15, 3, 15, 10, 10, 8, 9, 10, 6, 15, 8, 15, 3, 6, 6, 8,
            15, 3, 15, 15, 15, 15, 15, 15, 15, 15, 15, 15, 3, 15, 15, 8,
        ],
    ];

    private readonly record struct Mode(
        int Subsets,
        int PartitionBits,
        int RotationBits,
        int IndexSelectionBits,
        int ColorBits,
        int AlphaBits,
        int EndpointPBits,
        int SharedPBits,
        int IndexBits0,
        int IndexBits1);

    public static Result<byte[]> Decode(int width, int height, ReadOnlySpan<byte> data) =>
        BcDecoder.Decode(width, height, data, BlockBytes, DecodeBlock);

    private static void DecodeBlock(ReadOnlySpan<byte> block, Span<byte> tile)
    {
        int position = 0;
        int mode = 0;
        while (mode < 8 && Bit(block, position++) == 0) mode++;
        if (mode == 8)
        {
            tile.Clear();
            return;
        }
        var info = Modes[mode];
        int modePBits = info.EndpointPBits != 0 ? info.EndpointPBits : info.SharedPBits;
        int partition = Bits(block, ref position, info.PartitionBits);
        int rotation = Bits(block, ref position, info.RotationBits);
        int indexSelection = Bits(block, ref position, info.IndexSelectionBits);

        Span<int> red = stackalloc int[6];
        Span<int> green = stackalloc int[6];
        Span<int> blue = stackalloc int[6];
        Span<int> alpha = stackalloc int[6];
        int endpoints = info.Subsets * 2;
        for (int i = 0; i < endpoints; i++) red[i] = Bits(block, ref position, info.ColorBits) << modePBits;
        for (int i = 0; i < endpoints; i++) green[i] = Bits(block, ref position, info.ColorBits) << modePBits;
        for (int i = 0; i < endpoints; i++) blue[i] = Bits(block, ref position, info.ColorBits) << modePBits;
        if (info.AlphaBits > 0)
        {
            for (int i = 0; i < endpoints; i++) alpha[i] = Bits(block, ref position, info.AlphaBits) << modePBits;
        }
        else
        {
            alpha.Fill(255);
        }

        if (modePBits != 0)
        {
            for (int subset = 0; subset < info.Subsets; subset++)
            {
                int first = Bits(block, ref position, modePBits);
                int second = info.SharedPBits == 0 ? Bits(block, ref position, modePBits) : first;
                int low = subset * 2;
                red[low] |= first;
                red[low + 1] |= second;
                green[low] |= first;
                green[low + 1] |= second;
                blue[low] |= first;
                blue[low + 1] |= second;
                alpha[low] |= first;
                alpha[low + 1] |= second;
            }
        }

        int colorBits = info.ColorBits + modePBits;
        for (int i = 0; i < endpoints; i++)
        {
            red[i] = ExpandBits(red[i], colorBits);
            green[i] = ExpandBits(green[i], colorBits);
            blue[i] = ExpandBits(blue[i], colorBits);
        }
        if (info.AlphaBits > 0)
        {
            int alphaBits = info.AlphaBits + modePBits;
            for (int i = 0; i < endpoints; i++) alpha[i] = ExpandBits(alpha[i], alphaBits);
        }

        bool secondPlane = info.IndexBits1 != 0;
        int primaryBits = info.IndexBits0;
        int secondaryBits = secondPlane ? info.IndexBits1 : info.IndexBits0;
        int primaryNext = position;
        int secondaryNext = position + (secondPlane ? info.Subsets * (16 * primaryBits - 1) : 0);

        for (int idx = 0; idx < 16; idx++)
        {
            int subset = 0;
            int anchor = 0;
            if (info.Subsets == 2)
            {
                subset = PartitionTwo[partition] >> idx & 1;
                anchor = subset != 0 ? AnchorTwo[partition] : 0;
            }
            else if (info.Subsets == 3)
            {
                subset = (int)(PartitionThree[partition] >> (2 * idx) & 3);
                anchor = subset != 0 ? AnchorThree[subset - 1][partition] : 0;
            }
            int anchorBits = idx == anchor ? 1 : 0;
            int primaryIndex = Bits(block, ref primaryNext, primaryBits - anchorBits);
            int secondaryIndex = secondPlane ? Bits(block, ref secondaryNext, secondaryBits - anchorBits) : primaryIndex;

            int colorIndex = indexSelection == 0 ? primaryIndex : secondaryIndex;
            int alphaIndex = indexSelection == 0 ? secondaryIndex : primaryIndex;
            int colorWeight = Weights[indexSelection == 0 ? primaryBits - 2 : secondaryBits - 2][colorIndex];
            int alphaWeight = Weights[indexSelection == 0 ? secondaryBits - 2 : primaryBits - 2][alphaIndex];
            int first = subset * 2;
            int second = first + 1;

            int r = Interpolate(red[first], red[second], colorWeight);
            int g = Interpolate(green[first], green[second], colorWeight);
            int b = Interpolate(blue[first], blue[second], colorWeight);
            int a = Interpolate(alpha[first], alpha[second], alphaWeight);
            switch (rotation)
            {
                case 1: (a, r) = (r, a); break;
                case 2: (a, g) = (g, a); break;
                case 3: (a, b) = (b, a); break;
            }
            tile[idx * 4] = (byte)r;
            tile[idx * 4 + 1] = (byte)g;
            tile[idx * 4 + 2] = (byte)b;
            tile[idx * 4 + 3] = (byte)a;
        }
    }

    internal static int Interpolate(int first, int second, int weight) => (first * (64 - weight) + second * weight + 32) >> 6;

    private static int ExpandBits(int value, int bits)
    {
        int shifted = value << (8 - bits);
        return shifted | shifted >> bits;
    }

    private static int Bit(ReadOnlySpan<byte> block, int position) => block[position >> 3] >> (position & 7) & 1;

    private static int Bits(ReadOnlySpan<byte> block, ref int position, int count)
    {
        int value = 0;
        for (int i = 0; i < count; i++) value |= Bit(block, position + i) << i;
        position += count;
        return value;
    }
}
