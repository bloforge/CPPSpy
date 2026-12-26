namespace CppSpy.Core.Assets;

internal static class BcDecoder
{
    private const int Bc4BlockBytes = 8;
    private const int TileBytes = 64;

    private static readonly int[] PixelOrder = [15, 11, 7, 3, 14, 10, 6, 2, 13, 9, 5, 1, 12, 8, 4, 0];

    private static readonly int[][] EacModifiers =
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

    internal delegate void BlockDecoder(ReadOnlySpan<byte> block, Span<byte> tile);

    public static Result<byte[]> Bc4(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, Bc4BlockBytes, (block, tile) => WriteGrey(tile, block, Bc4Values));

    public static Result<byte[]> Bc5(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, 2 * Bc4BlockBytes, (block, tile) => WriteRedGreen(tile, block, Bc4Values));

    public static Result<byte[]> EacR(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, Bc4BlockBytes, (block, tile) => WriteGrey(tile, block, EacUnsignedValues));

    public static Result<byte[]> EacRSigned(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, Bc4BlockBytes, (block, tile) => WriteGrey(tile, block, EacSignedValues));

    public static Result<byte[]> EacRg(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, 2 * Bc4BlockBytes, (block, tile) => WriteRedGreen(tile, block, EacUnsignedValues));

    public static Result<byte[]> EacRgSigned(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, 2 * Bc4BlockBytes, (block, tile) => WriteRedGreen(tile, block, EacSignedValues));

    private delegate void ChannelDecoder(ReadOnlySpan<byte> block, Span<byte> values);

    internal static Result<byte[]> Decode(int width, int height, ReadOnlySpan<byte> data, int blockBytes, BlockDecoder decode)
    {
        if (width < 1 || height < 1) return Result<byte[]>.Fail("texture size is not valid");
        long blocks = (long)((width + 3) / 4) * ((height + 3) / 4);
        if (data.Length < blocks * blockBytes) return Result<byte[]>.Fail("texture data is shorter than its size");
        var rgba = new byte[(long)width * height * 4];
        Span<byte> tile = stackalloc byte[TileBytes];
        int offset = 0;
        for (int top = 0; top < height; top += 4)
        {
            for (int left = 0; left < width; left += 4)
            {
                decode(data.Slice(offset, blockBytes), tile);
                offset += blockBytes;
                EtcDecoder.CopyTile(tile, rgba, width, height, left, top);
            }
        }
        return Result<byte[]>.Ok(rgba);
    }

    private static void WriteGrey(Span<byte> tile, ReadOnlySpan<byte> block, ChannelDecoder decodeChannel)
    {
        Span<byte> values = stackalloc byte[16];
        decodeChannel(block, values);
        for (int i = 0; i < 16; i++)
        {
            tile[i * 4] = values[i];
            tile[i * 4 + 1] = values[i];
            tile[i * 4 + 2] = values[i];
            tile[i * 4 + 3] = 255;
        }
    }

    private static void WriteRedGreen(Span<byte> tile, ReadOnlySpan<byte> block, ChannelDecoder decodeChannel)
    {
        Span<byte> red = stackalloc byte[16];
        Span<byte> green = stackalloc byte[16];
        decodeChannel(block[..Bc4BlockBytes], red);
        decodeChannel(block.Slice(Bc4BlockBytes, Bc4BlockBytes), green);
        for (int i = 0; i < 16; i++)
        {
            tile[i * 4] = red[i];
            tile[i * 4 + 1] = green[i];
            tile[i * 4 + 2] = 0;
            tile[i * 4 + 3] = 255;
        }
    }

    internal static void Bc4Values(ReadOnlySpan<byte> block, Span<byte> values)
    {
        Span<int> levels = stackalloc int[8];
        int a0 = block[0];
        int a1 = block[1];
        levels[0] = a0;
        levels[1] = a1;
        if (a0 > a1)
        {
            for (int k = 2; k < 8; k++) levels[k] = ((8 - k) * a0 + (k - 1) * a1) / 7;
        }
        else
        {
            for (int k = 2; k < 6; k++) levels[k] = ((6 - k) * a0 + (k - 1) * a1) / 5;
            levels[6] = 0;
            levels[7] = 255;
        }
        ulong bits = 0;
        for (int i = 0; i < 6; i++) bits |= (ulong)block[2 + i] << (8 * i);
        for (int i = 0; i < 16; i++) values[i] = (byte)levels[(int)(bits >> (3 * i) & 7)];
    }

    private static void EacUnsignedValues(ReadOnlySpan<byte> block, Span<byte> values)
    {
        int multiplier = EacMultiplier(block);
        var table = EacModifiers[block[1] & 0xF];
        ulong bits = BigEndianBits(block);
        for (int i = 0; i < 16; i++, bits >>= 3)
        {
            int value = block[0] * 8 + multiplier * table[bits & 7] + 4;
            values[PixelOrder[i]] = (byte)Math.Clamp(value >> 3, 0, 255);
        }
    }

    private static void EacSignedValues(ReadOnlySpan<byte> block, Span<byte> values)
    {
        int multiplier = EacMultiplier(block);
        var table = EacModifiers[block[1] & 0xF];
        int baseValue = (sbyte)block[0];
        ulong bits = BigEndianBits(block);
        for (int i = 0; i < 16; i++, bits >>= 3)
        {
            int value = baseValue * 8 + multiplier * table[bits & 7] + 1023;
            values[PixelOrder[i]] = (byte)Math.Clamp(value >> 3, 0, 255);
        }
    }

    private static int EacMultiplier(ReadOnlySpan<byte> block)
    {
        int multiplier = block[1] >> 1 & 0x78;
        return multiplier == 0 ? 1 : multiplier;
    }

    private static ulong BigEndianBits(ReadOnlySpan<byte> block)
    {
        ulong bits = 0;
        for (int i = 0; i < 8; i++) bits = bits << 8 | block[i];
        return bits;
    }
}
