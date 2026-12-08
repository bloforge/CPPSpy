using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using CppSpy.App.Documents;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public sealed class PictureView : DockPanel, IDisposable
{
    private const double MinScale = 1.0 / 64;
    private const double MaxScale = 64;
    private const double ZoomStep = 1.25;
    private static readonly DrawingBrush Checker = CreateChecker();
    private static readonly (string Text, TextureChannel Channel)[] ChannelButtons =
    [
        ("rgb", TextureChannel.Color),
        ("r", TextureChannel.Red),
        ("g", TextureChannel.Green),
        ("b", TextureChannel.Blue),
        ("a", TextureChannel.Alpha),
    ];

    private readonly PictureData _data;
    private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly Grid _stage = new();
    private readonly Image _image = new();
    private readonly MatrixTransform _transform = new();
    private readonly TextBlock _info = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly List<ToggleButton> _channels = [];
    private double _scale = 1;
    private double _offsetX;
    private double _offsetY;
    private bool _fitted;
    private int _generation;
    private string _status = string.Empty;
    private Point _dragStart;
    private bool _disposed;

    public PictureView(PictureData data, BitmapSource bitmap)
    {
        _data = data;
        _image.Source = bitmap;
        _image.Width = data.Width;
        _image.Height = data.Height;
        _image.Stretch = Stretch.Fill;
        _stage.Width = data.Width;
        _stage.Height = data.Height;
        _stage.RenderTransform = _transform;
        _stage.Children.Add(new Rectangle { Width = data.Width, Height = data.Height, Fill = Checker });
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
        toolbar.Children.Add(ToolButton("fit", Fit));
        toolbar.Children.Add(ToolButton("100%", () => ZoomTo(1)));
        toolbar.Children.Add(ToolButton("+", () => ZoomAround(ZoomStep, ViewCenter())));
        toolbar.Children.Add(ToolButton("-", () => ZoomAround(1 / ZoomStep, ViewCenter())));
        foreach (var (text, channel) in ChannelButtons)
        {
            var toggle = new ToggleButton { Content = text, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0), IsChecked = channel == TextureChannel.Color, Tag = channel };
            toggle.Click += (_, _) => ShowChannel(channel);
            _channels.Add(toggle);
            toolbar.Children.Add(toggle);
        }
        toolbar.Children.Add(ToolButton("copy", CopyImage));
        toolbar.Children.Add(ToolButton("save png", SavePng));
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

    private static Button ToolButton(string text, Action click)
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

    private void ShowChannel(TextureChannel channel)
    {
        foreach (var toggle in _channels) toggle.IsChecked = Equals(toggle.Tag, channel);
        ShowChannelAsync(channel);
    }

    private async void ShowChannelAsync(TextureChannel channel)
    {
        int generation = ++_generation;
        var bitmap = await Task.Run(() => TexturePicture.Render(_data, channel));
        if (generation != _generation || _disposed) return;
        _image.Source = bitmap;
    }

    private void CopyImage()
    {
        if (_image.Source is not BitmapSource source) return;
        try
        {
            Clipboard.SetImage(source);
            SetStatus("copied to clipboard");
        }
        catch (Exception exception) when (exception is ExternalException)
        {
            SetStatus("failed to copy to clipboard");
        }
    }

    private void SavePng()
    {
        if (_image.Source is not BitmapSource source) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save picture as PNG",
            Filter = "PNG image (*.png)|*.png|All files (*.*)|*.*",
            FileName = SafeFileName(_data.Name) + ".png",
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        SavePngAsync(source, dialog.FileName);
    }

    private async void SavePngAsync(BitmapSource source, string path)
    {
        SetStatus("saving png...");
        try
        {
            await Task.Run(() =>
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(source));
                using var file = File.Create(path);
                encoder.Save(file);
            });
            SetStatus($"saved {PathDisplay.Mask(path)}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            SetStatus($"failed to save {PathDisplay.Mask(path)}");
        }
    }

    private static string SafeFileName(string name)
    {
        foreach (char character in System.IO.Path.GetInvalidFileNameChars()) name = name.Replace(character, '_');
        return string.IsNullOrWhiteSpace(name) ? "texture" : name;
    }

    private void SetStatus(string text)
    {
        _status = text;
        UpdateInfo();
    }

    private void FitIfNeeded()
    {
        if (!_fitted) Fit();
    }

    private void Fit()
    {
        double availableWidth = _canvas.ActualWidth, availableHeight = _canvas.ActualHeight;
        if (availableWidth <= 0 || availableHeight <= 0) return;
        double scale = Math.Clamp(Math.Min(availableWidth / _data.Width, availableHeight / _data.Height), MinScale, MaxScale);
        _fitted = true;
        Place(scale, (availableWidth - _data.Width * scale) / 2, (availableHeight - _data.Height * scale) / 2);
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
        string text = $"{_data.Width} x {_data.Height} px    {TextureFormatLabel.Name(_data.Format)}    mip levels {_data.MipCount}    {_scale * 100:0.#}%";
        _info.Text = _status.Length == 0 ? text : text + "    " + _status;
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
