using System.Windows;
using System.Windows.Controls;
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
    private static readonly HashSet<Border> Borders = new();
    private static BitmapSource? _source;
    private static bool _hooked;
    private static bool _queued;
    private static int _version;
    private static bool _buttons = true;
    private static double _strength = 1;
    private static readonly DependencyProperty OriginalProperty =
        DependencyProperty.RegisterAttached("Original", typeof(object), typeof(Glass), new PropertyMetadata(null));

    public static void Initialize()
    {
        EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) => { if (sender is ButtonBase button && button.Tag is not "caption") Buttons.Add(button); }));
        EventManager.RegisterClassHandler(typeof(ButtonBase), FrameworkElement.UnloadedEvent,
            new RoutedEventHandler((sender, _) => { if (sender is ButtonBase removedButton) Buttons.Remove(removedButton); }));
    }

    public static void Track(Border border) => Borders.Add(border);

    public static void Untrack(Border border) => Borders.Remove(border);

    public static void ShowOnButtons(bool shown, Window owner)
    {
        if (_buttons == shown) return;
        _buttons = shown;
        if (shown) RefreshAll(owner);
        else
            foreach (var button in Buttons) Restore(button);
    }

    public static void SetStrength(int opacity, Window owner)
    {
        double strength = Math.Clamp(opacity, 0, 100) / 100.0;
        if (_strength == strength) return;
        _strength = strength;
        _version++;
        RefreshAll(owner);
    }

    private static void Restore(ButtonBase button)
    {
        if (button.GetValue(StateProperty) is null) return;
        button.ClearValue(StateProperty);
        object original = button.GetValue(OriginalProperty);
        if (original is Brush brush) button.Background = brush;
        else button.ClearValue(Control.BackgroundProperty);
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
            owner.LayoutUpdated += (_, _) => QueueRefresh(owner);
            _hooked = true;
        }
        RefreshAll(owner);
    }

    private static void QueueRefresh(Window owner)
    {
        if (_queued) return;
        _queued = true;
        owner.Dispatcher.BeginInvoke(() =>
        {
            _queued = false;
            RefreshAll(owner);
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    private static void RefreshAll(Window owner)
    {
        if (_buttons)
            foreach (var button in Buttons.ToArray())
                if (Window.GetWindow(button) == owner) Refresh(button, owner, brush => Cover(button, brush));
        foreach (var border in Borders.ToArray())
            if (Window.GetWindow(border) == owner) Refresh(border, owner, brush => border.Background = brush);
    }

    private static void Cover(ButtonBase button, Brush brush)
    {
        if (button.GetValue(OriginalProperty) is null) button.SetValue(OriginalProperty, button.ReadLocalValue(Control.BackgroundProperty));
        brush.Opacity = _strength;
        button.Background = brush;
    }

    private static void Refresh(FrameworkElement element, Window owner, Action<Brush> setBackground)
    {
        if (_source is null || element.ActualWidth <= 0 || element.ActualHeight <= 0 || !element.IsVisible) return;

        var origin = element.TranslatePoint(new Point(0, 0), owner);
        double scale = _source.PixelWidth / owner.ActualWidth;
        var viewbox = new Rect(origin.X * scale, origin.Y * scale, element.ActualWidth * scale, element.ActualHeight * scale);
        if (element.GetValue(StateProperty) is ValueTuple<Rect, int> previous && previous.Item1 == viewbox && previous.Item2 == _version) return;

        element.SetValue(StateProperty, (viewbox, _version));
        setBackground(new ImageBrush(_source) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = viewbox });
    }
}
