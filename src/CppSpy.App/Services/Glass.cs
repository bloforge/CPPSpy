using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace CppSpy.App.Services;

public static class Glass
{
    private const double BlurRadius = 18;
    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached("State", typeof(object), typeof(Glass), new PropertyMetadata(null));
    private static readonly HashSet<ButtonBase> Buttons = new();
    private static BitmapSource? _source;
    private static bool _hooked;
    private static int _version;

    public static void Initialize()
    {
        EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => { if (sender is ButtonBase button && button.Tag is not "caption") Buttons.Add(button); }));
        EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.UnloadedEvent,
            new RoutedEventHandler((sender, _) => { if (sender is ButtonBase removedButton) Buttons.Remove(removedButton); }));
    }

    public static void Capture(FrameworkElement backdrop, Window owner)
    {
        backdrop.UpdateLayout();
        int width = (int)Math.Ceiling(owner.ActualWidth);
        int height = (int)Math.Ceiling(owner.ActualHeight);
        if (width <= 0 || height <= 0) return;

        var blurred = new Rectangle
        {
            Width = width,
            Height = height,
            Fill = new VisualBrush(backdrop),
            Effect = new BlurEffect { Radius = BlurRadius },
        };
        blurred.Measure(new Size(width, height));
        blurred.Arrange(new Rect(0, 0, width, height));
        var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        target.Render(blurred);
        target.Freeze();

        _source = target;
        _version++;
        if (!_hooked)
        {
            owner.LayoutUpdated += (_, _) => RefreshAll(owner);
            _hooked = true;
        }
        RefreshAll(owner);
    }

    private static void RefreshAll(Window owner)
    {
        foreach (var button in Buttons.ToArray())
            if (Window.GetWindow(button) == owner) Refresh(button, owner);
    }

    private static void Refresh(ButtonBase button, Window owner)
    {
        if (_source is null || button.ActualWidth <= 0 || button.ActualHeight <= 0 || !button.IsVisible) return;

        var origin = button.TranslatePoint(new Point(0, 0), owner);
        double scale = _source.PixelWidth / owner.ActualWidth;
        var viewbox = new Rect(origin.X * scale, origin.Y * scale, button.ActualWidth * scale, button.ActualHeight * scale);
        if (button.GetValue(StateProperty) is ValueTuple<Rect, int> previous && previous.Item1 == viewbox && previous.Item2 == _version) return;

        button.SetValue(StateProperty, (viewbox, _version));
        button.Background = new ImageBrush(_source) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = viewbox };
    }
}
