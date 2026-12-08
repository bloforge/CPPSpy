namespace CppSpy.Core.Assets;

public static class PixelProbe
{
    public static int? Index(int width, int height, int x, int y)
    {
        if (width <= 0 || height <= 0 || x < 0 || y < 0 || x >= width || y >= height) return null;
        long index = ((long)y * width + x) * 4;
        return index + 4 <= int.MaxValue ? (int)index : null;
    }

    public static string Hex(byte[] rgba, int index) =>
        $"#{rgba[index]:X2}{rgba[index + 1]:X2}{rgba[index + 2]:X2}{rgba[index + 3]:X2}";
}
