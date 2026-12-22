using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.Services;

public static class CursorShapes
{
    public const string Windows = "Windows";
    public const string File = "File";
    public const int MinSize = 16, MaxSize = 96;
    private const double Units = 32;

    public static readonly IReadOnlyList<string> Drawn = new[] { "Arrow", "Kite", "Dot", "Ring", "Cross" };

    public static DrawingGroup Draw(string shape, Color color, bool link)
    {
        var contrast = color.R * 0.3 + color.G * 0.59 + color.B * 0.11 > 110 ? Colors.Black : Colors.White;
        var fill = new SolidColorBrush(link ? contrast : color);
        var edge = new SolidColorBrush(link ? color : contrast);
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(Brushes.Transparent, null, new RectangleGeometry(new Rect(0, 0, Units, Units))));
        switch (shape)
        {
            case "Dot":
                Add(drawing, fill, edge, 1.5, new EllipseGeometry(new Point(16, 16), 5.5, 5.5));
                break;
            case "Ring":
                Add(drawing, null, edge, 5, new EllipseGeometry(new Point(16, 16), 9, 9));
                Add(drawing, null, fill, 2.6, new EllipseGeometry(new Point(16, 16), 9, 9));
                Add(drawing, fill, edge, 0.8, new EllipseGeometry(new Point(16, 16), 1.8, 1.8));
                break;
            case "Cross":
                var lines = Geometry.Parse("M16,3 L16,12 M16,20 L16,29 M3,16 L12,16 M20,16 L29,16");
                Add(drawing, null, edge, 4.4, lines);
                Add(drawing, null, fill, 2, lines);
                break;
            case "Kite":
                Add(drawing, fill, edge, 1.8, Geometry.Parse("M3,3 L11.5,27 L15.6,15.6 L27,11.5 Z"));
                break;
            default:
                Add(drawing, fill, edge, 1.6, Geometry.Parse("M4,2.5 L4,24 L9.4,19.2 L13,27.6 L17,25.9 L13.5,17.7 L20.6,17.2 Z"));
                break;
        }
        drawing.Freeze();
        return drawing;
    }

    public static Result<Cursor> Make(string shape, int size, Color color, bool link)
    {
        size = Math.Clamp(size, MinSize, MaxSize);
        var hot = shape switch { "Dot" or "Ring" or "Cross" => new Point(16, 16), "Kite" => new Point(3, 3), _ => new Point(4, 2.5) };
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.PushTransform(new ScaleTransform(size / Units, size / Units));
            context.DrawDrawing(Draw(shape, color, link));
        }
        var picture = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        picture.Render(visual);
        return FromPicture(picture, (int)(hot.X * size / Units), (int)(hot.Y * size / Units));
    }

    public static Result<Cursor> Open(string path, int size)
    {
        try
        {
            if (Path.GetExtension(path).ToLowerInvariant() is ".cur" or ".ani") return Result<Cursor>.Ok(new Cursor(path, scaleWithDpi: true));
            using var stream = System.IO.File.OpenRead(path);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            double scale = Math.Clamp(size, MinSize, MaxSize) / (double)Math.Max(frame.PixelWidth, frame.PixelHeight);
            return FromPicture(new TransformedBitmap(frame, new ScaleTransform(scale, scale)), 0, 0);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or FileFormatException)
        {
            return Result<Cursor>.Fail($"could not open {Path.GetFileName(path)} as a cursor");
        }
    }

    private static Result<Cursor> FromPicture(BitmapSource picture, int hotX, int hotY)
    {
        var straight = new FormatConvertedBitmap(picture, PixelFormats.Bgra32, null, 0);
        byte[] pixels = new byte[straight.PixelWidth * straight.PixelHeight * 4];
        straight.CopyPixels(pixels, straight.PixelWidth * 4, 0);
        var file = CursorFile.Write(straight.PixelWidth, straight.PixelHeight, hotX, hotY, pixels);
        if (!file.IsOk) return Result<Cursor>.Fail(file.Error!);
        using var stream = new MemoryStream(file.Value!);
        return Result<Cursor>.Ok(new Cursor(stream, scaleWithDpi: true));
    }

    private static void Add(DrawingGroup drawing, Brush? fill, Brush edge, double width, Geometry shape) =>
        drawing.Children.Add(new GeometryDrawing(fill, new Pen(edge, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, shape));
}
