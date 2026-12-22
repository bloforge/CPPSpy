using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using CppSpy.App.Services;

namespace CppSpy.App.Controls;

public sealed class ClickRipple : Canvas
{
    private const double Radius = 22;
    private const int MaxRings = 6;
    private static readonly Duration Time = TimeSpan.FromMilliseconds(380);

    public ClickRipple() => IsHitTestVisible = false;

    public void Show(Point at)
    {
        if (!AppSettings.Shared.ClickRipple || !SystemParameters.ClientAreaAnimation || Children.Count >= MaxRings) return;
        var scale = new ScaleTransform(0.2, 0.2);
        var ring = new Ellipse { Width = Radius * 2, Height = Radius * 2, StrokeThickness = 2, RenderTransform = scale, RenderTransformOrigin = new Point(0.5, 0.5) };
        ring.SetResourceReference(Shape.StrokeProperty, ThemePalette.AccentKey);
        SetLeft(ring, at.X - Radius);
        SetTop(ring, at.Y - Radius);
        Children.Add(ring);
        var grow = new DoubleAnimation(1, Time) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        var fade = new DoubleAnimation(0.9, 0, Time);
        fade.Completed += (_, _) => Children.Remove(ring);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        ring.BeginAnimation(OpacityProperty, fade);
    }
}
