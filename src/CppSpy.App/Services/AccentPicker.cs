using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CppSpy.App.Services;

public static class AccentPicker
{
    private const int SampleWidth = 48;

    public static async Task<Color?> FromPictureAsync(string source)
    {
        var pixels = await Task.Run(() => ReadPixels(source));
        return pixels is null ? null : Dominant(pixels);
    }

    public static string ToHex(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    internal static Color? Dominant(IReadOnlyList<Color> pixels)
    {
        double red = 0, green = 0, blue = 0, weight = 0;
        foreach (var pixel in pixels)
        {
            if (pixel.A < 128) continue;
            double max = Math.Max(pixel.R, Math.Max(pixel.G, pixel.B)) / 255.0;
            double min = Math.Min(pixel.R, Math.Min(pixel.G, pixel.B)) / 255.0;
            double saturation = max == 0 ? 0 : (max - min) / max;
            if (max < 0.2 || saturation < 0.15) continue;
            double w = saturation * max;
            red += pixel.R * w;
            green += pixel.G * w;
            blue += pixel.B * w;
            weight += w;
        }
        if (weight == 0) return null;
        return Color.FromRgb((byte)(red / weight), (byte)(green / weight), (byte)(blue / weight));
    }

    private static List<Color>? ReadPixels(string source)
    {
        try
        {
            using var stream = Open(source);
            if (stream is null) return null;
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            double scale = Math.Min(1.0, SampleWidth / (double)frame.PixelWidth);
            var scaled = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
            var bgra = new FormatConvertedBitmap(scaled, PixelFormats.Bgra32, null, 0);
            int width = bgra.PixelWidth;
            int height = bgra.PixelHeight;
            if (width <= 0 || height <= 0) return null;
            var buffer = new byte[width * height * 4];
            bgra.CopyPixels(buffer, width * 4, 0);
            var pixels = new List<Color>(width * height);
            for (int i = 0; i < buffer.Length; i += 4)
                pixels.Add(Color.FromArgb(buffer[i + 3], buffer[i + 2], buffer[i + 1], buffer[i]));
            return pixels;
        }
        catch (Exception exception) when (exception is IOException or NotSupportedException or UriFormatException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static Stream? Open(string source)
    {
        if (source.StartsWith("pack://", StringComparison.OrdinalIgnoreCase))
            return Application.GetResourceStream(new Uri(source, UriKind.Absolute))?.Stream;
        return File.Exists(source) ? File.OpenRead(source) : null;
    }
}
