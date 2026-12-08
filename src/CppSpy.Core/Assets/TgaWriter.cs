namespace CppSpy.Core.Assets;

public static class TgaWriter
{
    private const int HeaderSize = 18;
    private const byte TopLeftWith8AlphaBits = 0x28;

    public static Result<byte[]> Encode(byte[] rgba, int width, int height)
    {
        if (width <= 0 || height <= 0 || width > ushort.MaxValue || height > ushort.MaxValue)
            return Result<byte[]>.Fail($"{width}x{height} is not a size a tga file can hold");
        long pixels = (long)width * height;
        if (rgba.Length != pixels * 4) return Result<byte[]>.Fail("pixel data does not match the size");
        var bgra = TextureChannels.ToBgra(rgba);
        var file = new byte[HeaderSize + bgra.Length];
        file[2] = 2;
        file[12] = (byte)width;
        file[13] = (byte)(width >> 8);
        file[14] = (byte)height;
        file[15] = (byte)(height >> 8);
        file[16] = 32;
        file[17] = TopLeftWith8AlphaBits;
        Array.Copy(bgra, 0, file, HeaderSize, bgra.Length);
        return Result<byte[]>.Ok(file);
    }
}
