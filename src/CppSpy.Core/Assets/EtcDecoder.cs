namespace CppSpy.Core.Assets;

internal static class EtcDecoder
{
    internal const int BlockBytes = 8;

    private static readonly int[][] Modifiers =
    [
        [2, 8],
        [5, 17],
        [9, 29],
        [13, 42],
        [18, 60],
        [24, 80],
        [33, 106],
        [47, 183],
    ];

    private static readonly int[][] PunchThroughModifiers =
    [
        [0, 8],
        [0, 17],
        [0, 29],
        [0, 42],
        [0, 60],
        [0, 80],
        [0, 106],
        [0, 183],
    ];

    public static Result<byte[]> Etc1ToRgba(int width, int height, ReadOnlySpan<byte> data)
    {
        long blocksX = (width + 3) / 4;
        long blocksY = (height + 3) / 4;
        if (width < 1 || height < 1 || data.Length < blocksX * blocksY * BlockBytes)
            return Result<byte[]>.Fail("texture data is shorter than its size");
        var rgba = new byte[(long)width * height * 4];
        Span<byte> tile = stackalloc byte[64];
        int offset = 0;
        for (int top = 0; top < height; top += 4)
        {
            for (int left = 0; left < width; left += 4)
            {
                DecodeTile(data.Slice(offset, BlockBytes), tile, (data[offset + 3] & 2) != 0, punchThrough: false);
                CopyTile(tile, rgba, width, height, left, top);
                offset += BlockBytes;
            }
        }
        return Result<byte[]>.Ok(rgba);
    }

    internal static void CopyTile(ReadOnlySpan<byte> tile, byte[] rgba, int width, int height, int left, int top)
    {
        for (int y = 0; y < 4 && top + y < height; y++)
        {
            for (int x = 0; x < 4 && left + x < width; x++)
            {
                tile.Slice((y * 4 + x) * 4, 4).CopyTo(rgba.AsSpan(((top + y) * width + left + x) * 4, 4));
            }
        }
    }

    internal static int DecodeTile(ReadOnlySpan<byte> block, Span<byte> tile, bool differential, bool punchThrough)
    {
        int[,] bases = BaseColors(block, differential);
        bool opaque = (block[3] & 2) != 0;
        int[][] table = punchThrough && !opaque ? PunchThroughModifiers : Modifiers;
        int firstCodeword = block[3] >> 5;
        int secondCodeword = (block[3] >> 2) & 7;
        bool flip = (block[3] & 1) != 0;
        uint msbs = (uint)(block[4] << 8 | block[5]);
        uint lsbs = (uint)(block[6] << 8 | block[7]);
        int transparent = 0;
        for (int x = 0; x < 4; x++)
        {
            for (int y = 0; y < 4; y++)
            {
                int bit = x * 4 + y;
                int subblock = (flip ? y : x) >= 2 ? 1 : 0;
                int lsb = (int)((lsbs >> bit) & 1);
                int msb = (int)((msbs >> bit) & 1);
                int modifier = table[subblock == 0 ? firstCodeword : secondCodeword][lsb];
                if (msb != 0) modifier = -modifier;
                int to = (y * 4 + x) * 4;
                for (int channel = 0; channel < 3; channel++)
                    tile[to + channel] = (byte)Math.Clamp(bases[subblock, channel] + modifier, 0, 255);
                tile[to + 3] = 255;
                if (punchThrough && !opaque && msb == 1 && lsb == 0)
                {
                    tile[to + 3] = 0;
                    transparent |= 1 << (y * 4 + x);
                }
            }
        }
        return transparent;
    }

    private static int[,] BaseColors(ReadOnlySpan<byte> block, bool differential)
    {
        var bases = new int[2, 3];
        for (int channel = 0; channel < 3; channel++)
        {
            int value = block[channel];
            if (!differential)
            {
                bases[0, channel] = (value >> 4) * 17;
                bases[1, channel] = (value & 15) * 17;
                continue;
            }
            int first = value >> 3;
            int delta = value & 7;
            if (delta >= 4) delta -= 8;
            bases[0, channel] = Expand5(first);
            bases[1, channel] = Expand5(Math.Clamp(first + delta, 0, 31));
        }
        return bases;
    }

    internal static int Expand5(int value) => (value << 3) | (value >> 2);
}
