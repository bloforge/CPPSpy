using System.Windows;
using System.Windows.Media;

namespace CppSpy.App.Controls;

public sealed class StarField : FrameworkElement
{
    private const int Seed = 1979;
    private const int Count = 260;
    private static readonly byte[] DimAlphas = { 40, 70, 110, 160 };
    private static readonly List<Star> Field = Scatter();

    private Brush[] _dim = Array.Empty<Brush>();
    private Brush _bright = Brushes.White;
    private Brush _halo = Brushes.White;

    public StarField()
    {
        IsHitTestVisible = false;
        CacheMode = new BitmapCache { SnapsToDevicePixels = true };
        Tint = Colors.White;
        SizeChanged += (_, _) => InvalidateVisual();
    }

    public Color Tint
    {
        set
        {
            _dim = DimAlphas.Select(a => Level(value, a)).ToArray();
            _bright = Level(value, 235);
            _halo = Level(value, 22);
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        foreach (var star in Field)
        {
            var at = new Point(star.X * ActualWidth, star.Y * ActualHeight);
            if (star.Bright)
            {
                drawingContext.DrawEllipse(_halo, null, at, star.Radius * 3, star.Radius * 3);
                drawingContext.DrawEllipse(_bright, null, at, star.Radius, star.Radius);
            }
            else
            {
                drawingContext.DrawEllipse(_dim[star.Level], null, at, star.Radius, star.Radius);
            }
        }
    }

    private static List<Star> Scatter()
    {
        var random = new Random(Seed);
        var stars = new List<Star>(Count);
        for (int i = 0; i < Count; i++)
        {
            double x = random.NextDouble();
            double y = random.NextDouble();
            if (random.Next(12) == 0)
                stars.Add(new Star(x, y, 1.4, 0, true));
            else
                stars.Add(new Star(x, y, 0.5 + random.NextDouble() * 0.8, random.Next(DimAlphas.Length), false));
        }
        return stars;
    }

    private static Brush Level(Color tint, byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, tint.R, tint.G, tint.B));
        brush.Freeze();
        return brush;
    }

    private sealed record Star(double X, double Y, double Radius, int Level, bool Bright);
}
