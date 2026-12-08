using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

internal static class IntegerFormatDecoder
{
    private delegate void PixelWriter(ReadOnlySpan<byte> pixel, Span<byte> rgba);

    public static Result<byte[]> Sixteen(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, 2, WriteSixteen);

    public static Result<byte[]> Rg16(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, 2, WriteRg16);

    public static Result<byte[]> Rg32(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, 4, WriteRg32);

    public static Result<byte[]> Rgb48(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, 6, WriteRgb48);

    public static Result<byte[]> Rgba64(int width, int height, ReadOnlySpan<byte> data) => Decode(width, height, data, 8, WriteRgba64);

    private static Result<byte[]> Decode(int width, int height, ReadOnlySpan<byte> data, int bytesPerPixel, PixelWriter write)
    {
        if (width < 1 || height < 1) return Result<byte[]>.Fail("texture size is not valid");
        long pixels = (long)width * height;
        if (pixels > int.MaxValue / 4) return Result<byte[]>.Fail("texture is too large to decode");
        if (data.Length < pixels * bytesPerPixel) return Result<byte[]>.Fail("texture data is shorter than its size");
        var rgba = new byte[pixels * 4];
        for (int i = 0; i < pixels; i++) write(data.Slice(i * bytesPerPixel, bytesPerPixel), rgba.AsSpan(i * 4, 4));
        return Result<byte[]>.Ok(rgba);
    }

    private static void WriteSixteen(ReadOnlySpan<byte> pixel, Span<byte> rgba)
    {
        byte grey = Scale(BinaryPrimitives.ReadUInt16LittleEndian(pixel));
        rgba[0] = grey;
        rgba[1] = grey;
        rgba[2] = grey;
        rgba[3] = 255;
    }

    private static void WriteRg16(ReadOnlySpan<byte> pixel, Span<byte> rgba)
    {
        rgba[0] = pixel[0];
        rgba[1] = pixel[1];
        rgba[2] = 0;
        rgba[3] = 255;
    }

    private static void WriteRg32(ReadOnlySpan<byte> pixel, Span<byte> rgba)
    {
        rgba[0] = Scale(BinaryPrimitives.ReadUInt16LittleEndian(pixel));
        rgba[1] = Scale(BinaryPrimitives.ReadUInt16LittleEndian(pixel[2..]));
        rgba[2] = 0;
        rgba[3] = 255;
    }

    private static void WriteRgb48(ReadOnlySpan<byte> pixel, Span<byte> rgba)
    {
        for (int channel = 0; channel < 3; channel++)
            rgba[channel] = Scale(BinaryPrimitives.ReadUInt16LittleEndian(pixel[(channel * 2)..]));
        rgba[3] = 255;
    }

    private static void WriteRgba64(ReadOnlySpan<byte> pixel, Span<byte> rgba)
    {
        for (int channel = 0; channel < 4; channel++)
            rgba[channel] = Scale(BinaryPrimitives.ReadUInt16LittleEndian(pixel[(channel * 2)..]));
    }

    private static byte Scale(int value) => (byte)((value * 255 + 32767) / 65535);
}
