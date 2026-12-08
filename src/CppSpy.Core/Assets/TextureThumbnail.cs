namespace CppSpy.Core.Assets;

public static class TextureThumbnail
{
    public const int SourceLimit = 4096;

    public static Result<DecodedTexture> Make(AssetRow row, IReadOnlyDictionary<string, StreamSource>? streams, int side)
    {
        var texture = TextureImage.Decode(row, streams, SourceLimit);
        return texture.IsOk ? Result<DecodedTexture>.Ok(Fit(texture.Value!, side)) : texture;
    }

    public static DecodedTexture Fit(DecodedTexture source, int maxSide)
    {
        if (source.Width <= maxSide && source.Height <= maxSide) return source;
        double scale = (double)maxSide / Math.Max(source.Width, source.Height);
        int width = Math.Max(1, (int)Math.Round(source.Width * scale));
        int height = Math.Max(1, (int)Math.Round(source.Height * scale));
        var rgba = new byte[width * height * 4];
        for (int y = 0; y < height; y++)
        {
            int top = y * source.Height / height;
            int bottom = Math.Max(top + 1, (y + 1) * source.Height / height);
            for (int x = 0; x < width; x++)
            {
                int left = x * source.Width / width;
                int right = Math.Max(left + 1, (x + 1) * source.Width / width);
                Average(source, left, top, right, bottom, rgba, (y * width + x) * 4);
            }
        }
        return new DecodedTexture(width, height, rgba);
    }

    public static byte[] Bgra(DecodedTexture texture)
    {
        var bytes = new byte[texture.Rgba.Length];
        for (int i = 0; i < bytes.Length; i += 4)
        {
            bytes[i] = texture.Rgba[i + 2];
            bytes[i + 1] = texture.Rgba[i + 1];
            bytes[i + 2] = texture.Rgba[i];
            bytes[i + 3] = texture.Rgba[i + 3];
        }
        return bytes;
    }

    private static void Average(DecodedTexture source, int left, int top, int right, int bottom, byte[] target, int offset)
    {
        long red = 0, green = 0, blue = 0, alpha = 0;
        for (int y = top; y < bottom; y++)
        {
            for (int x = left; x < right; x++)
            {
                int index = (y * source.Width + x) * 4;
                red += source.Rgba[index];
                green += source.Rgba[index + 1];
                blue += source.Rgba[index + 2];
                alpha += source.Rgba[index + 3];
            }
        }
        long count = (long)(right - left) * (bottom - top);
        target[offset] = (byte)(red / count);
        target[offset + 1] = (byte)(green / count);
        target[offset + 2] = (byte)(blue / count);
        target[offset + 3] = (byte)(alpha / count);
    }
}
