namespace CppSpy.Core.Assets;

public enum TextureChannel
{
    Color,
    Red,
    Green,
    Blue,
    Alpha,
}

public static class TextureChannels
{
    public static byte[] Select(byte[] rgba, TextureChannel channel)
    {
        if (channel == TextureChannel.Color) return rgba;
        int offset = channel switch
        {
            TextureChannel.Red => 0,
            TextureChannel.Green => 1,
            TextureChannel.Blue => 2,
            _ => 3,
        };
        var result = new byte[rgba.Length];
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            byte value = rgba[i + offset];
            result[i] = value;
            result[i + 1] = value;
            result[i + 2] = value;
            result[i + 3] = 255;
        }
        return result;
    }

    public static byte[] ToBgra(byte[] rgba)
    {
        var bgra = new byte[rgba.Length];
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            bgra[i] = rgba[i + 2];
            bgra[i + 1] = rgba[i + 1];
            bgra[i + 2] = rgba[i];
            bgra[i + 3] = rgba[i + 3];
        }
        return bgra;
    }
}
