namespace CppSpy.Core.Assets;

internal static class DxtDecoder
{
    private const int ColourBlockBytes = 8;

    public static Result<byte[]> Dxt1(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, 8, alpha: false);

    public static Result<byte[]> Dxt5(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, 16, alpha: true);

    private static Result<byte[]> Decode(int width, int height, ReadOnlySpan<byte> data, int blockBytes, bool alpha)
    {
        if (width < 1 || height < 1) return Result<byte[]>.Fail("texture size is not valid");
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
                if (alpha)
                {
                    DecodeColour(block.Slice(8), tile, fourColours: true);
                    DecodeAlpha(block[..8], tile);
                }
                else
                {
                    DecodeColour(block, tile, fourColours: false);
                }
                EtcDecoder.CopyTile(tile, rgba, width, height, left, top);
            }
        }
        return Result<byte[]>.Ok(rgba);
    }

    private static void DecodeColour(ReadOnlySpan<byte> block, Span<byte> tile, bool fourColours)
    {
        int c0 = block[0] | block[1] << 8;
        int c1 = block[2] | block[3] << 8;
        Span<int> palette = stackalloc int[12];
        Expand565(c0, palette.Slice(0, 3));
        Expand565(c1, palette.Slice(3, 3));
        if (fourColours || c0 > c1)
        {
            for (int channel = 0; channel < 3; channel++)
            {
                palette[6 + channel] = (2 * palette[channel] + palette[3 + channel]) / 3;
                palette[9 + channel] = (palette[channel] + 2 * palette[3 + channel]) / 3;
            }
        }
        else
        {
            for (int channel = 0; channel < 3; channel++)
            {
                palette[6 + channel] = (palette[channel] + palette[3 + channel]) / 2;
                palette[9 + channel] = 0;
            }
        }
        uint indices = (uint)(block[4] | block[5] << 8 | block[6] << 16 | block[7] << 24);
        for (int i = 0; i < 16; i++)
        {
            int index = (int)(indices >> (2 * i) & 3);
            int to = i * 4;
            tile[to] = (byte)palette[index * 3];
            tile[to + 1] = (byte)palette[index * 3 + 1];
            tile[to + 2] = (byte)palette[index * 3 + 2];
            tile[to + 3] = (byte)(!fourColours && c0 <= c1 && index == 3 ? 0 : 255);
        }
    }

    private static void DecodeAlpha(ReadOnlySpan<byte> block, Span<byte> tile)
    {
        int a0 = block[0];
        int a1 = block[1];
        Span<int> levels = stackalloc int[8];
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
        for (int i = 0; i < 16; i++)
        {
            int index = (int)(bits >> (3 * i) & 7);
            tile[i * 4 + 3] = (byte)levels[index];
        }
    }

    private static void Expand565(int value, Span<int> rgb)
    {
        int r = value >> 11 & 0x1F;
        int g = value >> 5 & 0x3F;
        int b = value & 0x1F;
        rgb[0] = (r << 3) | (r >> 2);
        rgb[1] = (g << 2) | (g >> 4);
        rgb[2] = (b << 3) | (b >> 2);
    }
}
