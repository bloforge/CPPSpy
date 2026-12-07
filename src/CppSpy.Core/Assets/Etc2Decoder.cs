namespace CppSpy.Core.Assets;

internal static class Etc2Decoder
{
    private const int ColorBlockBytes = 8;
    private const int AlphaBlockBytes = 8;

    private static readonly int[] Distances = [3, 6, 11, 16, 23, 32, 41, 64];

    private static readonly int[][] AlphaModifiers =
    [
        [-3, -6, -9, -15, 2, 5, 8, 14],
        [-3, -7, -10, -13, 2, 6, 9, 12],
        [-2, -5, -8, -13, 1, 4, 7, 12],
        [-2, -4, -6, -13, 1, 3, 5, 12],
        [-3, -6, -8, -12, 2, 5, 7, 11],
        [-3, -7, -9, -11, 2, 6, 8, 10],
        [-4, -7, -8, -11, 3, 6, 7, 10],
        [-3, -5, -8, -11, 2, 4, 7, 10],
        [-2, -6, -8, -10, 1, 5, 7, 9],
        [-2, -5, -8, -10, 1, 4, 7, 9],
        [-2, -4, -8, -10, 1, 3, 7, 9],
        [-2, -5, -7, -10, 1, 4, 6, 9],
        [-3, -4, -7, -10, 2, 3, 6, 9],
        [-1, -2, -3, -10, 0, 1, 2, 9],
        [-4, -6, -8, -9, 3, 5, 7, 8],
        [-3, -5, -7, -9, 2, 4, 6, 8],
    ];

    public static Result<byte[]> Rgb(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, Variant.Rgb);

    public static Result<byte[]> Rgba1(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, Variant.Rgba1);

    public static Result<byte[]> Rgba8(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, Variant.Rgba8);

    private enum Variant
    {
        Rgb,
        Rgba1,
        Rgba8,
    }

    private static Result<byte[]> Decode(int width, int height, ReadOnlySpan<byte> data, Variant variant)
    {
        if (width < 1 || height < 1) return Result<byte[]>.Fail("texture size is not valid");
        int blockBytes = variant == Variant.Rgba8 ? ColorBlockBytes + AlphaBlockBytes : ColorBlockBytes;
        long blocks = (long)((width + 3) / 4) * ((height + 3) / 4);
        if (data.Length < blocks * blockBytes) return Result<byte[]>.Fail("texture data is shorter than its size");
        var rgba = new byte[(long)width * height * 4];
        Span<byte> tile = stackalloc byte[64];
        int offset = 0;
        for (int top = 0; top < height; top += 4)
        {
            for (int left = 0; left < width; left += 4)
            {
                var block = data.Slice(offset, blockBytes);
                offset += blockBytes;
                if (variant == Variant.Rgba8)
                {
                    DecodeColor(block.Slice(AlphaBlockBytes), tile, punchThrough: false);
                    DecodeAlpha(block[..AlphaBlockBytes], tile);
                }
                else
                {
                    DecodeColor(block, tile, punchThrough: variant == Variant.Rgba1);
                }
                EtcDecoder.CopyTile(tile, rgba, width, height, left, top);
            }
        }
        return Result<byte[]>.Ok(rgba);
    }

    private static void DecodeColor(ReadOnlySpan<byte> block, Span<byte> tile, bool punchThrough)
    {
        bool differential = (block[3] & 2) != 0;
        if (!differential && !punchThrough)
        {
            EtcDecoder.DecodeTile(block, tile, differential: false, punchThrough: false);
            return;
        }
        int red = (block[0] >> 3) + SignedDelta(block[0]);
        int green = (block[1] >> 3) + SignedDelta(block[1]);
        int blue = (block[2] >> 3) + SignedDelta(block[2]);
        if (red is < 0 or > 31) DecodeT(block, tile, punchThrough);
        else if (green is < 0 or > 31) DecodeH(block, tile, punchThrough);
        else if (blue is < 0 or > 31) DecodePlanar(block, tile);
        else EtcDecoder.DecodeTile(block, tile, differential: true, punchThrough);
    }

    private static int SignedDelta(byte value)
    {
        int delta = value & 7;
        return delta >= 4 ? delta - 8 : delta;
    }

    private static void DecodeT(ReadOnlySpan<byte> block, Span<byte> tile, bool punchThrough)
    {
        int d0 = block[0], d1 = block[1], d2 = block[2], d3 = block[3];
        int r0 = (d0 << 3 & 0xC0) | (d0 << 4 & 0x30) | (d0 >> 1 & 0xC) | (d0 & 3);
        int g0 = (d1 & 0xF0) | (d1 >> 4);
        int b0 = (d1 & 0x0F) | (d1 << 4 & 0xF0);
        int r1 = (d2 & 0xF0) | (d2 >> 4);
        int g1 = (d2 & 0x0F) | (d2 << 4 & 0xF0);
        int b1 = (d3 & 0xF0) | (d3 >> 4);
        int distance = Distances[(d3 >> 1 & 6) | (d3 & 1)];
        int[] palette =
        [
            r0, g0, b0,
            Clamp(r1 + distance), Clamp(g1 + distance), Clamp(b1 + distance),
            r1, g1, b1,
            Clamp(r1 - distance), Clamp(g1 - distance), Clamp(b1 - distance),
        ];
        WritePalette(block, tile, palette, punchThrough);
    }

    private static void DecodeH(ReadOnlySpan<byte> block, Span<byte> tile, bool punchThrough)
    {
        int d0 = block[0], d1 = block[1], d2 = block[2], d3 = block[3];
        int r0 = (d0 << 1 & 0xF0) | (d0 >> 3 & 0xF);
        int g0 = (d0 << 5 & 0xE0) | (d1 & 0x10);
        g0 |= g0 >> 4;
        int b0 = (d1 & 8) | (d1 << 1 & 6) | (d2 >> 7);
        b0 |= b0 << 4;
        int r1 = (d2 << 1 & 0xF0) | (d2 >> 3 & 0xF);
        int g1 = (d2 << 5 & 0xE0) | (d3 >> 3 & 0x10);
        g1 |= g1 >> 4;
        int b1 = (d3 << 1 & 0xF0) | (d3 >> 3 & 0xF);
        int index = (d3 & 4) | (d3 << 1 & 2);
        if (r0 > r1 || (r0 == r1 && (g0 > g1 || (g0 == g1 && b0 >= b1)))) index++;
        int distance = Distances[index];
        int[] palette =
        [
            Clamp(r0 + distance), Clamp(g0 + distance), Clamp(b0 + distance),
            Clamp(r0 - distance), Clamp(g0 - distance), Clamp(b0 - distance),
            Clamp(r1 + distance), Clamp(g1 + distance), Clamp(b1 + distance),
            Clamp(r1 - distance), Clamp(g1 - distance), Clamp(b1 - distance),
        ];
        WritePalette(block, tile, palette, punchThrough);
    }

    private static void WritePalette(ReadOnlySpan<byte> block, Span<byte> tile, int[] palette, bool punchThrough)
    {
        bool opaque = (block[3] & 2) != 0;
        uint msbs = (uint)(block[4] << 8 | block[5]);
        uint lsbs = (uint)(block[6] << 8 | block[7]);
        for (int x = 0; x < 4; x++)
        {
            for (int y = 0; y < 4; y++)
            {
                int bit = x * 4 + y;
                int index = (int)((msbs >> bit) & 1) * 2 + (int)((lsbs >> bit) & 1);
                int to = (y * 4 + x) * 4;
                for (int channel = 0; channel < 3; channel++) tile[to + channel] = (byte)palette[index * 3 + channel];
                tile[to + 3] = (byte)(punchThrough && !opaque && index == 2 ? 0 : 255);
            }
        }
    }

    private static void DecodePlanar(ReadOnlySpan<byte> block, Span<byte> tile)
    {
        int d0 = block[0], d1 = block[1], d2 = block[2], d3 = block[3];
        int d4 = block[4], d5 = block[5], d6 = block[6], d7 = block[7];
        int originR = ((d0 << 1) & 0xFC) | ((d0 >> 5) & 3);
        int og = ((d0 << 7) & 0x80) | (d1 & 0x7E) | (d0 & 1);
        int ob = ((d1 << 7) & 0x80) | ((d2 << 2) & 0x60) | ((d2 << 3) & 0x18) | ((d3 >> 5) & 4);
        ob |= ob >> 6;
        int hr = ((d3 << 1) & 0xF8) | ((d3 << 2) & 4) | ((d3 >> 5) & 3);
        int hg = (d4 & 0xFE) | (d4 >> 7);
        int hb = ((d4 << 7) & 0x80) | ((d5 >> 1) & 0x7C);
        hb |= hb >> 6;
        int vr = ((d5 << 5) & 0xE0) | ((d6 >> 3) & 0x1C) | ((d5 >> 1) & 3);
        int vg = ((d6 << 3) & 0xF8) | ((d7 >> 5) & 6) | ((d6 >> 4) & 1);
        int vb = (d7 << 2) | ((d7 >> 4) & 3);
        int[] origin = [originR & 0xFF, og & 0xFF, ob & 0xFF];
        int[] horizontal = [hr & 0xFF, hg & 0xFF, hb & 0xFF];
        int[] vertical = [vr & 0xFF, vg & 0xFF, vb & 0xFF];
        for (int y = 0; y < 4; y++)
        {
            for (int x = 0; x < 4; x++)
            {
                int to = (y * 4 + x) * 4;
                for (int channel = 0; channel < 3; channel++)
                {
                    int value = (x * (horizontal[channel] - origin[channel]) + y * (vertical[channel] - origin[channel]) + 4 * origin[channel] + 2) >> 2;
                    tile[to + channel] = (byte)Math.Clamp(value, 0, 255);
                }
                tile[to + 3] = 255;
            }
        }
    }

    private static void DecodeAlpha(ReadOnlySpan<byte> block, Span<byte> tile)
    {
        int baseValue = block[0];
        int multiplier = block[1] >> 4;
        int[] table = AlphaModifiers[block[1] & 0xF];
        ulong bits = 0;
        for (int i = 0; i < 8; i++) bits = bits << 8 | block[i];
        for (int i = 0; i < 16; i++, bits >>= 3)
        {
            int value = multiplier == 0 ? baseValue : Clamp(baseValue + multiplier * table[(int)(bits & 7)]);
            int x = 3 - i / 4;
            int y = 3 - i % 4;
            tile[(y * 4 + x) * 4 + 3] = (byte)value;
        }
    }

    private static int Clamp(int value) => Math.Clamp(value, 0, 255);
}
