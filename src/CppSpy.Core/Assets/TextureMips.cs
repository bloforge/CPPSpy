namespace CppSpy.Core.Assets;

public static class TextureMips
{
    public static int MipWidth(int size, int level) => Math.Max(1, size >> level);

    public static int LevelFor(int width, int height, int mipCount, int side)
    {
        int last = Math.Max(1, mipCount) - 1;
        int level = 0;
        while (level < last && Math.Max(MipWidth(width, level + 1), MipWidth(height, level + 1)) >= side) level++;
        return level;
    }

    public static bool TryRange(int format, int width, int height, int level, out long offset, out long size)
    {
        offset = 0;
        size = 0;
        for (int i = 0; i < level; i++)
        {
            long bytes = LevelBytes(format, MipWidth(width, i), MipWidth(height, i));
            if (bytes < 0) return false;
            offset += bytes;
        }
        size = LevelBytes(format, MipWidth(width, level), MipWidth(height, level));
        return size > 0;
    }

    private static long LevelBytes(int format, int width, int height)
    {
        if (UncompressedBytesPerPixel(format) is { } bytesPerPixel) return (long)width * height * bytesPerPixel;
        if (BlockBytes(format) is { } block)
        {
            long blocksX = (width + block.Dimension - 1) / block.Dimension;
            long blocksY = (height + block.Dimension - 1) / block.Dimension;
            return blocksX * blocksY * block.Bytes;
        }
        return -1;
    }

    private static int? UncompressedBytesPerPixel(int format) => format switch
    {
        1 or 63 => 1,
        2 or 7 or 9 or 13 or 15 or 62 => 2,
        3 or 8 => 3,
        4 or 5 or 14 or 16 or 18 or 22 or 72 => 4,
        17 or 19 or 74 => 8,
        23 => 12,
        6 or 20 => 16,
        73 => 6,
        _ => null,
    };

    private static (int Dimension, int Bytes)? BlockBytes(int format) => format switch
    {
        10 or 26 or 34 or 35 or 41 or 42 or 45 or 46 => (4, 8),
        11 or 12 or 24 or 25 or 27 or 36 or 43 or 44 or 47 => (4, 16),
        >= 48 and <= 53 => (AstcDimension(format - 48), 16),
        >= 54 and <= 59 => (AstcDimension(format - 54), 16),
        >= 66 and <= 71 => (AstcDimension(format - 66), 16),
        _ => null,
    };

    private static int AstcDimension(int index) => index switch
    {
        0 => 4,
        1 => 5,
        2 => 6,
        3 => 8,
        4 => 10,
        _ => 12,
    };
}
