using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

internal static class FloatFormatDecoder
{
    private delegate void PixelWriter(ReadOnlySpan<byte> pixel, Span<byte> rgba, float exposure);

    public static Result<byte[]> RHalf(int width, int height, ReadOnlySpan<byte> data, float exposure = 1f) =>
        Decode(width, height, data, 2, exposure, (pixel, rgba, e) => WriteGrey(rgba, ReadHalf(pixel, 0), e));

    public static Result<byte[]> RgHalf(int width, int height, ReadOnlySpan<byte> data, float exposure = 1f) =>
        Decode(width, height, data, 4, exposure, (pixel, rgba, e) => WriteRgb(rgba, ReadHalf(pixel, 0), ReadHalf(pixel, 2), 0, e));

    public static Result<byte[]> RFloat(int width, int height, ReadOnlySpan<byte> data, float exposure = 1f) =>
        Decode(width, height, data, 4, exposure, (pixel, rgba, e) => WriteGrey(rgba, ReadSingle(pixel, 0), e));

    public static Result<byte[]> RgFloat(int width, int height, ReadOnlySpan<byte> data, float exposure = 1f) =>
        Decode(width, height, data, 8, exposure, (pixel, rgba, e) => WriteRgb(rgba, ReadSingle(pixel, 0), ReadSingle(pixel, 4), 0, e));

    public static Result<byte[]> RgbFloat(int width, int height, ReadOnlySpan<byte> data, float exposure = 1f) =>
        Decode(width, height, data, 12, exposure, (pixel, rgba, e) => WriteRgb(rgba, ReadSingle(pixel, 0), ReadSingle(pixel, 4), ReadSingle(pixel, 8), e));

    public static Result<byte[]> RgbaFloat(int width, int height, ReadOnlySpan<byte> data, float exposure = 1f) =>
        Decode(width, height, data, 16, exposure, (pixel, rgba, e) =>
        {
            WriteRgb(rgba, ReadSingle(pixel, 0), ReadSingle(pixel, 4), ReadSingle(pixel, 8), e);
            rgba[3] = ToByte(ReadSingle(pixel, 12), 1f);
        });

    public static Result<byte[]> RgbaHalf(int width, int height, ReadOnlySpan<byte> data, float exposure = 1f) =>
        Decode(width, height, data, 8, exposure, (pixel, rgba, e) =>
        {
            WriteRgb(rgba, ReadHalf(pixel, 0), ReadHalf(pixel, 2), ReadHalf(pixel, 4), e);
            rgba[3] = ToByte(ReadHalf(pixel, 6), 1f);
        });

    public static Result<byte[]> ArgbFloat(int width, int height, ReadOnlySpan<byte> data, float exposure = 1f) =>
        Decode(width, height, data, 16, exposure, (pixel, rgba, e) =>
        {
            WriteRgb(rgba, ReadSingle(pixel, 4), ReadSingle(pixel, 8), ReadSingle(pixel, 12), e);
            rgba[3] = ToByte(ReadSingle(pixel, 0), 1f);
        });

    public static Result<byte[]> Rgb9e5(int width, int height, ReadOnlySpan<byte> data, float exposure = 1f) =>
        Decode(width, height, data, 4, exposure, (pixel, rgba, e) =>
        {
            uint word = BinaryPrimitives.ReadUInt32LittleEndian(pixel);
            int exponent = (int)(word >> 27) - 24;
            float red = MathF.ScaleB(word & 0x1FF, exponent);
            float green = MathF.ScaleB(word >> 9 & 0x1FF, exponent);
            float blue = MathF.ScaleB(word >> 18 & 0x1FF, exponent);
            WriteRgb(rgba, red, green, blue, e);
        });

    private static Result<byte[]> Decode(int width, int height, ReadOnlySpan<byte> data, int bytesPerPixel, float exposure, PixelWriter write)
    {
        if (width < 1 || height < 1) return Result<byte[]>.Fail("texture size is not valid");
        long pixels = (long)width * height;
        if (pixels > int.MaxValue / 4) return Result<byte[]>.Fail("texture is too large to decode");
        if (data.Length < pixels * bytesPerPixel) return Result<byte[]>.Fail("texture data is shorter than its size");
        var rgba = new byte[pixels * 4];
        for (int i = 0; i < pixels; i++) write(data.Slice(i * bytesPerPixel, bytesPerPixel), rgba.AsSpan(i * 4, 4), exposure);
        return Result<byte[]>.Ok(rgba);
    }

    private static float ReadHalf(ReadOnlySpan<byte> pixel, int offset) => (float)BinaryPrimitives.ReadHalfLittleEndian(pixel[offset..]);

    private static float ReadSingle(ReadOnlySpan<byte> pixel, int offset) => BinaryPrimitives.ReadSingleLittleEndian(pixel[offset..]);

    private static void WriteGrey(Span<byte> rgba, float value, float exposure)
    {
        byte grey = ToByte(value, exposure);
        rgba[0] = grey;
        rgba[1] = grey;
        rgba[2] = grey;
        rgba[3] = 255;
    }

    private static void WriteRgb(Span<byte> rgba, float red, float green, float blue, float exposure)
    {
        rgba[0] = ToByte(red, exposure);
        rgba[1] = ToByte(green, exposure);
        rgba[2] = ToByte(blue, exposure);
        rgba[3] = 255;
    }

    private static byte ToByte(float value, float exposure) =>
        float.IsNaN(value) ? (byte)0 : (byte)MathF.Round(Math.Clamp(value * exposure, 0f, 1f) * 255f);
}
