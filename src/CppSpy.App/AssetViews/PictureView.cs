using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;

namespace CppSpy.App.AssetViews;

public sealed class PictureView : DockPanel, IDisposable
{
    private const double MinScale = 1.0 / 64;
    private const double MaxScale = 64;
    private const double ZoomStep = 1.25;
    private static readonly DrawingBrush Checker = CreateChecker();

    private readonly BitmapSource _source;
    private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly Grid _stage = new();
    private readonly Image _image = new();
    private readonly MatrixTransform _transform = new();
    private readonly TextBlock _info = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private double _scale = 1;
    private double _offsetX;
    private double _offsetY;
    private bool _fitted;
    private Point _dragStart;
    private bool _disposed;

    public PictureView(BitmapSource source)
    {
        _source = source;
        int width = source.PixelWidth, height = source.PixelHeight;
        _image.Source = source;
        _image.Width = width;
        _image.Height = height;
        _image.Stretch = Stretch.Fill;
        _stage.Width = width;
        _stage.Height = height;
        _stage.RenderTransform = _transform;
        _stage.Children.Add(new Rectangle { Width = width, Height = height, Fill = Checker });
        _stage.Children.Add(_image);
        _canvas.Children.Add(_stage);
        _canvas.SizeChanged += (_, _) => FitIfNeeded();
        _canvas.MouseWheel += OnMouseWheel;
        _canvas.MouseLeftButtonDown += OnMouseDown;
        _canvas.MouseMove += OnMouseMove;
        _canvas.MouseLeftButtonUp += OnMouseUp;
        _canvas.MouseLeave += OnMouseUp;
        MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) Fit(); };
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(4) };
        toolbar.Children.Add(Button("fit", Fit));
        toolbar.Children.Add(Button("100%", () => ZoomTo(1)));
        toolbar.Children.Add(Button("+", () => ZoomAround(ZoomStep, ViewCenter())));
        toolbar.Children.Add(Button("-", () => ZoomAround(1 / ZoomStep, ViewCenter())));
        toolbar.Children.Add(_info);
        DockPanel.SetDock(toolbar, Dock.Top);
        Children.Add(toolbar);
        Children.Add(_canvas);
        UpdateInfo();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
        _image.Source = null;
    }

    private static Button Button(string text, Action click)
    {
        var button = new Button { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0) };
        button.Click += (_, _) => click();
        return button;
    }

    private static DrawingBrush CreateChecker()
    {
        var light = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));
        var dark = new SolidColorBrush(Color.FromRgb(0xCC, 0xCC, 0xCC));
        light.Freeze();
        dark.Freeze();
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing(light, null, new RectangleGeometry(new Rect(0, 0, 16, 16))));
        group.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new Rect(0, 0, 8, 8))));
        group.Children.Add(new GeometryDrawing(dark, null, new RectangleGeometry(new Rect(8, 8, 8, 8))));
        var brush = new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            Viewbox = new Rect(0, 0, 16, 16),
            ViewboxUnits = BrushMappingMode.Absolute,
            Viewport = new Rect(0, 0, 16, 16),
            ViewportUnits = BrushMappingMode.Absolute,
        };
        brush.Freeze();
        return brush;
    }

    private void FitIfNeeded()
    {
        if (!_fitted) Fit();
    }

    private void Fit()
    {
        double availableWidth = _canvas.ActualWidth, availableHeight = _canvas.ActualHeight;
        if (availableWidth <= 0 || availableHeight <= 0) return;
        double scale = Math.Clamp(Math.Min(availableWidth / _source.PixelWidth, availableHeight / _source.PixelHeight), MinScale, MaxScale);
        _fitted = true;
        Place(scale, (availableWidth - _source.PixelWidth * scale) / 2, (availableHeight - _source.PixelHeight * scale) / 2);
    }

    private void ZoomTo(double scale)
    {
        ZoomAround(scale / _scale, ViewCenter());
    }

    private Point ViewCenter() => new(_canvas.ActualWidth / 2, _canvas.ActualHeight / 2);

    private void ZoomAround(double factor, Point anchor)
    {
        if (!_fitted) return;
        double next = Math.Clamp(_scale * factor, MinScale, MaxScale);
        double ratio = next / _scale;
        Place(next, anchor.X - (anchor.X - _offsetX) * ratio, anchor.Y - (anchor.Y - _offsetY) * ratio);
    }

    private void Place(double scale, double offsetX, double offsetY)
    {
        _scale = scale;
        _offsetX = offsetX;
        _offsetY = offsetY;
        _transform.Matrix = new Matrix(scale, 0, 0, scale, offsetX, offsetY);
        RenderOptions.SetBitmapScalingMode(_image, scale >= 2 ? BitmapScalingMode.NearestNeighbor : BitmapScalingMode.HighQuality);
        UpdateInfo();
    }

    private void UpdateInfo()
    {
        _info.Text = $"{_source.PixelWidth} x {_source.PixelHeight} px    {_scale * 100:0.#}%";
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        e.Handled = true;
        if (!_fitted) return;
        ZoomAround(e.Delta > 0 ? ZoomStep : 1 / ZoomStep, e.GetPosition(_canvas));
    }

    private void OnMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 1) return;
        _dragStart = e.GetPosition(_canvas);
        _canvas.CaptureMouse();
        _canvas.Cursor = Cursors.SizeAll;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (!_canvas.IsMouseCaptured) return;
        var now = e.GetPosition(_canvas);
        Place(_scale, _offsetX + now.X - _dragStart.X, _offsetY + now.Y - _dragStart.Y);
        _dragStart = now;
    }

    private void OnMouseUp(object sender, MouseEventArgs e)
    {
        if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
        _canvas.Cursor = null;
    }
}
