namespace CppSpy.Core.Assets;

internal static class EtcDecoder
{
    private const int BlockBytes = 8;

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

    public static Result<byte[]> Etc1ToRgba(int width, int height, ReadOnlySpan<byte> data)
    {
        long blocksX = (width + 3) / 4;
        long blocksY = (height + 3) / 4;
        if (width < 1 || height < 1 || data.Length < blocksX * blocksY * BlockBytes)
            return Result<byte[]>.Fail("texture data is shorter than its size");
        var rgba = new byte[(long)width * height * 4];
        int offset = 0;
        for (int top = 0; top < height; top += 4)
        {
            for (int left = 0; left < width; left += 4)
            {
                DecodeBlock(data.Slice(offset, BlockBytes), rgba, width, height, left, top);
                offset += BlockBytes;
            }
        }
        return Result<byte[]>.Ok(rgba);
    }

    private static void DecodeBlock(ReadOnlySpan<byte> block, byte[] rgba, int width, int height, int left, int top)
    {
        int[,] bases = BaseColors(block);
        int flags = block[3];
        bool flip = (flags & 1) != 0;
        int firstCodeword = flags >> 5;
        int secondCodeword = (flags >> 2) & 7;
        uint msbs = (uint)(block[4] << 8 | block[5]);
        uint lsbs = (uint)(block[6] << 8 | block[7]);
        for (int x = 0; x < 4; x++)
        {
            for (int y = 0; y < 4; y++)
            {
                int px = left + x;
                int py = top + y;
                if (px >= width || py >= height) continue;
                int bit = x * 4 + y;
                int subblock = (flip ? y : x) >= 2 ? 1 : 0;
                int[] modifiers = Modifiers[subblock == 0 ? firstCodeword : secondCodeword];
                int modifier = modifiers[(lsbs >> bit) & 1];
                if (((msbs >> bit) & 1) != 0) modifier = -modifier;
                int to = (py * width + px) * 4;
                for (int channel = 0; channel < 3; channel++)
                    rgba[to + channel] = (byte)Math.Clamp(bases[subblock, channel] + modifier, 0, 255);
                rgba[to + 3] = 255;
            }
        }
    }

    private static int[,] BaseColors(ReadOnlySpan<byte> block)
    {
        var bases = new int[2, 3];
        bool differential = (block[3] & 2) != 0;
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

    private static int Expand5(int value) => (value << 3) | (value >> 2);
}
