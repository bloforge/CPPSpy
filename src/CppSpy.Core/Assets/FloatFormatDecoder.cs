using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

internal static class FloatFormatDecoder
{
    private delegate void PixelWriter(ReadOnlySpan<byte> pixel, Span<byte> rgba);

    public static Result<byte[]> RHalf(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, 2, (pixel, rgba) => WriteGrey(rgba, ReadHalf(pixel, 0)));

    public static Result<byte[]> RgHalf(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, 4, (pixel, rgba) => WriteRgb(rgba, ReadHalf(pixel, 0), ReadHalf(pixel, 2), 0));

    public static Result<byte[]> RFloat(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, 4, (pixel, rgba) => WriteGrey(rgba, ReadSingle(pixel, 0)));

    public static Result<byte[]> RgFloat(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, 8, (pixel, rgba) => WriteRgb(rgba, ReadSingle(pixel, 0), ReadSingle(pixel, 4), 0));

    public static Result<byte[]> RgbFloat(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, 12, (pixel, rgba) => WriteRgb(rgba, ReadSingle(pixel, 0), ReadSingle(pixel, 4), ReadSingle(pixel, 8)));

    public static Result<byte[]> RgbaFloat(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, 16, (pixel, rgba) =>
        {
            WriteRgb(rgba, ReadSingle(pixel, 0), ReadSingle(pixel, 4), ReadSingle(pixel, 8));
            rgba[3] = ToByte(ReadSingle(pixel, 12));
        });

    public static Result<byte[]> Rgb9e5(int width, int height, ReadOnlySpan<byte> data) =>
        Decode(width, height, data, 4, (pixel, rgba) =>
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(pixel);
            int exponent = (int)(word >> 27) - 24;
            float red = MathF.ScaleB(word & 0x1FF, exponent);
            float green = MathF.ScaleB(word >> 9 & 0x1FF, exponent);
            float blue = MathF.ScaleB(word >> 18 & 0x1FF, exponent);
            WriteRgb(rgba, red, green, blue);
        });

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

    private static float ReadHalf(ReadOnlySpan<byte> pixel, int offset) => (float)BinaryPrimitives.ReadHalfLittleEndian(pixel[offset..]);

    private static float ReadSingle(ReadOnlySpan<byte> pixel, int offset) => BinaryPrimitives.ReadSingleLittleEndian(pixel[offset..]);

    private static void WriteGrey(Span<byte> rgba, float value)
    {
        byte grey = ToByte(value);
        rgba[0] = grey;
        rgba[1] = grey;
        rgba[2] = grey;
        rgba[3] = 255;
    }

    private static void WriteRgb(Span<byte> rgba, float red, float green, float blue)
    {
        rgba[0] = ToByte(red);
        rgba[1] = ToByte(green);
        rgba[2] = ToByte(blue);
        rgba[3] = 255;
    }

    private static byte ToByte(float value) => float.IsNaN(value) ? (byte)0 : (byte)MathF.Round(Math.Clamp(value, 0f, 1f) * 255f);
}
