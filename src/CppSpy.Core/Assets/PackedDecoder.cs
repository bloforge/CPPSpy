using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

internal static class PackedDecoder
{
    internal delegate void PixelWriter(ReadOnlySpan<byte> pixel, Span<byte> rgba);

    public static Result<byte[]> Rgb565(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, 2, WriteRgb565);

    public static Result<byte[]> Argb4444(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, 2, WriteArgb4444);

    public static Result<byte[]> Rgba4444(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, 2, WriteRgba4444);

    public static Result<byte[]> RgbaHalf(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, 8, WriteRgbaHalf);

    internal static Result<byte[]> Decode(int width, int height, ReadOnlySpan<byte> data, int bytesPerPixel, PixelWriter write)
    {
        if (width < 1 || height < 1) return Result<byte[]>.Fail("texture size is not valid");
        long pixels = (long)width * height;
        if (pixels > int.MaxValue / 4) return Result<byte[]>.Fail("texture is too large to decode");
        if (data.Length < pixels * bytesPerPixel) return Result<byte[]>.Fail("texture data is shorter than its size");
        var rgba = new byte[pixels * 4];
        for (int i = 0; i < pixels; i++) write(data.Slice(i * bytesPerPixel, bytesPerPixel), rgba.AsSpan(i * 4, 4));
        return Result<byte[]>.Ok(rgba);
    }

    private static void WriteRgb565(ReadOnlySpan<byte> pixel, Span<byte> rgba)
    {
        int word = BinaryPrimitives.ReadUInt16LittleEndian(pixel);
        int r = word >> 11 & 0x1F;
        int g = word >> 5 & 0x3F;
        int b = word & 0x1F;
        rgba[0] = (byte)(r << 3 | r >> 2);
        rgba[1] = (byte)(g << 2 | g >> 4);
        rgba[2] = (byte)(b << 3 | b >> 2);
        rgba[3] = 255;
    }

    private static void WriteArgb4444(ReadOnlySpan<byte> pixel, Span<byte> rgba)
    {
        int word = BinaryPrimitives.ReadUInt16LittleEndian(pixel);
        rgba[0] = Nibble(word >> 8);
        rgba[1] = Nibble(word >> 4);
        rgba[2] = Nibble(word);
        rgba[3] = Nibble(word >> 12);
    }

    private static void WriteRgba4444(ReadOnlySpan<byte> pixel, Span<byte> rgba)
    {
        int word = BinaryPrimitives.ReadUInt16LittleEndian(pixel);
        rgba[0] = Nibble(word >> 12);
        rgba[1] = Nibble(word >> 8);
        rgba[2] = Nibble(word >> 4);
        rgba[3] = Nibble(word);
    }

    private static void WriteRgbaHalf(ReadOnlySpan<byte> pixel, Span<byte> rgba)
    {
        for (int channel = 0; channel < 4; channel++)
        {
            double value = Math.Clamp((double)BitConverter.ToHalf(pixel.Slice(channel * 2, 2)), 0.0, 1.0);
            rgba[channel] = (byte)Math.Round(value * 255, MidpointRounding.AwayFromZero);
        }
    }

    private static byte Nibble(int value)
    {
        int n = value & 0xF;
        return (byte)(n << 4 | n);
    }
}
