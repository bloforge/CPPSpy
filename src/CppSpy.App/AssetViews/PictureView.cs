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

    private readonly Func<int, int, Task<Result<PictureData>>> _load;
    private readonly Action? _openTab;
    private readonly Canvas _canvas = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly Grid _stage = new();
    private readonly Rectangle _backdrop = new() { Fill = Checker };
    private readonly Image _image = new();
    private readonly MatrixTransform _transform = new();
    private readonly TextBlock _info = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
    private readonly List<ToggleButton> _channels = [];
    private readonly ComboBox _mipBox = new() { Width = 80, Margin = new Thickness(0, 0, 4, 0), Visibility = Visibility.Collapsed };
    private readonly ComboBox _layerBox = new() { Width = 80, Margin = new Thickness(0, 0, 4, 0), Visibility = Visibility.Collapsed };
    private readonly TextBlock _pixel = new() { Margin = new Thickness(8, 2, 8, 4), FontFamily = new FontFamily("Consolas") };
    private readonly ComboBox _viewBox = new() { Width = 110, Margin = new Thickness(0, 0, 4, 0) };
    private readonly ComboBox _backgroundBox = new() { Width = 90, Margin = new Thickness(0, 0, 4, 0) };
    private readonly ToggleButton _crossToggle = new() { Content = "cross", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 4, 0), Visibility = Visibility.Collapsed };
    private PictureData _data;
    private TextureChannel _channel = TextureChannel.Color;
    private PictureMode _mode = PictureMode.AsIs;
    private NormalLayout _normal;
    private int _layer;
    private int _mip;
    private bool _cross;
    private int _stageWidth;
    private int _stageHeight;
    private double _scale = 1;
    private double _offsetX;
    private double _offsetY;
    private bool _fitted;
    private int _generation;
    private string _status = string.Empty;
    private Point _dragStart;
    private bool _moved;
    private bool _disposed;

    public PictureView(PictureData data, BitmapSource bitmap, Func<int, int, Task<Result<PictureData>>> load, Action? openTab = null)
    {
        _data = data;
        _load = load;
        _openTab = openTab;
        _image.Source = bitmap;
        _image.Stretch = Stretch.Fill;
        _stage.RenderTransform = _transform;
        _stage.Children.Add(_backdrop);
        _stage.Children.Add(_image);
        _canvas.Children.Add(_stage);
        _canvas.SizeChanged += (_, _) => FitIfNeeded();
        _canvas.MouseWheel += OnMouseWheel;
        _canvas.MouseLeftButtonDown += OnMouseDown;
        _canvas.MouseMove += OnMouseMove;
        _canvas.MouseLeftButtonUp += OnMouseLeftUp;
        _canvas.MouseLeave += OnMouseLeave;
        MouseLeftButtonDown += (_, e) => { if (e.ClickCount == 2) OpenOrFit(); };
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
        toolbar.Children.Add(_mipBox);
        toolbar.Children.Add(_layerBox);
        toolbar.Children.Add(_crossToggle);
        foreach (var item in new[] { "as is", "no alpha", "normal rg", "normal ag" }) _viewBox.Items.Add(item);
        _viewBox.SelectedIndex = 0;
        _viewBox.SelectionChanged += (_, _) => ChooseMode((PictureMode)_viewBox.SelectedIndex);
        toolbar.Children.Add(_viewBox);
        foreach (var item in new[] { "checker", "black", "white" }) _backgroundBox.Items.Add(item);
        _backgroundBox.SelectedIndex = 0;
        _backgroundBox.SelectionChanged += (_, _) => _backdrop.Fill = _backgroundBox.SelectedIndex switch { 1 => Brushes.Black, 2 => Brushes.White, _ => Checker };
        toolbar.Children.Add(_backgroundBox);
        if (openTab is not null) toolbar.Children.Add(ToolButton("open tab", openTab));
        toolbar.Children.Add(ToolButton("copy", CopyImage));
        toolbar.Children.Add(ToolButton("save png", SavePng));
        toolbar.Children.Add(_info);
        DockPanel.SetDock(toolbar, Dock.Top);
        Children.Add(toolbar);
        DockPanel.SetDock(_pixel, Dock.Bottom);
        Children.Add(_pixel);
        Children.Add(_canvas);
        SetupLevels();
        _normal = NormalMaps.Detect(data.Rgba);
        ShowBitmap(bitmap, data);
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

    private void SetupLevels()
    {
        if (_data.MipCount > 1)
        {
            for (int mip = 0; mip < _data.MipCount; mip++) _mipBox.Items.Add($"mip {mip}");
            _mipBox.SelectedIndex = 0;
            _mipBox.Visibility = Visibility.Visible;
            _mipBox.SelectionChanged += (_, _) => ChooseLevel(_mipBox.SelectedIndex, _layer);
        }
        if (_data.ImageCount > 1)
        {
            for (int layer = 0; layer < _data.ImageCount; layer++) _layerBox.Items.Add(_data.IsCube ? CubeCross.FaceName(layer) : $"layer {layer}");
            _layerBox.SelectedIndex = 0;
            _layerBox.Visibility = Visibility.Visible;
            _layerBox.SelectionChanged += (_, _) => ChooseLevel(_mip, _layerBox.SelectedIndex);
        }
        if (_data.IsCube && _data.ImageCount == 6)
        {
            _crossToggle.Visibility = Visibility.Visible;
            _crossToggle.Click += (_, _) => ChooseCross(_crossToggle.IsChecked == true);
        }
    }

    private void ChooseLevel(int mip, int layer)
    {
        if (_disposed) return;
        if (mip == _mip && layer == _layer && !_cross) return;
        _mip = mip;
        _layer = layer;
        Refresh(true);
    }

    private void ChooseCross(bool cross)
    {
        _cross = cross;
        _layerBox.IsEnabled = !cross;
        Refresh(true);
    }

    private void ChooseMode(PictureMode mode)
    {
        _mode = mode;
        Refresh(false);
    }

    private void ShowChannel(TextureChannel channel)
    {
        _channel = channel;
        foreach (var toggle in _channels) toggle.IsChecked = Equals(toggle.Tag, channel);
        Refresh(false);
    }

    private async void Refresh(bool reload)
    {
        int generation = ++_generation;
        if (reload)
        {
            var loaded = _cross ? await LoadCrossAsync() : await _load(_layer, _mip);
            if (generation != _generation || _disposed) return;
            if (!loaded.IsOk)
            {
                SetStatus(loaded.Error!);
                return;
            }
            _data = loaded.Value!;
            _normal = NormalMaps.Detect(_data.Rgba);
        }
        var data = _data;
        var channel = _channel;
        var mode = _mode;
        var bitmap = await Task.Run(() => TexturePicture.Render(data, channel, mode));
        if (generation != _generation || _disposed) return;
        ShowBitmap(bitmap, data);
    }

    private async Task<Result<PictureData>> LoadCrossAsync()
    {
        var faces = new List<byte[]>();
        int side = 0;
        for (int face = 0; face < 6; face++)
        {
            var loaded = await _load(face, _mip);
            if (!loaded.IsOk) return Result<PictureData>.Fail(loaded.Error!);
            side = loaded.Value!.Width;
            faces.Add(loaded.Value.Rgba);
        }
        var composed = await Task.Run(() => CubeCross.Compose(faces, side));
        if (!composed.IsOk) return Result<PictureData>.Fail(composed.Error!);
        var template = _data;
        return Result<PictureData>.Ok(new PictureData(template.Name, side * 4, side * 3, template.Format, template.MipCount, template.ImageCount, true, composed.Value!));
    }

    private void ShowBitmap(BitmapSource bitmap, PictureData data)
    {
        _image.Source = bitmap;
        if (data.Width != _stageWidth || data.Height != _stageHeight)
        {
            _stageWidth = data.Width;
            _stageHeight = data.Height;
            _stage.Width = data.Width;
            _stage.Height = data.Height;
            _backdrop.Width = data.Width;
            _backdrop.Height = data.Height;
            _image.Width = data.Width;
            _image.Height = data.Height;
            _fitted = false;
        }
        FitIfNeeded();
        UpdateInfo();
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

    private void OpenOrFit()
    {
        if (_openTab is null) Fit();
        else _openTab();
    }

    private void FitIfNeeded()
    {
        if (!_fitted) Fit();
    }

    private void Fit()
    {
        double availableWidth = _canvas.ActualWidth, availableHeight = _canvas.ActualHeight;
        if (availableWidth <= 0 || availableHeight <= 0 || _stageWidth == 0) return;
        double scale = Math.Clamp(Math.Min(availableWidth / _stageWidth, availableHeight / _stageHeight), MinScale, MaxScale);
        _fitted = true;
        Place(scale, (availableWidth - _stageWidth * scale) / 2, (availableHeight - _stageHeight * scale) / 2);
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
        if (_normal != NormalLayout.None) text += _normal == NormalLayout.RedGreen ? "    normal map rg" : "    normal map ag";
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
        _moved = false;
        _canvas.CaptureMouse();
        _canvas.Cursor = Cursors.SizeAll;
    }

    private void OnMouseMove(object sender, MouseEventArgs e)
    {
        var now = e.GetPosition(_canvas);
        if (!_canvas.IsMouseCaptured)
        {
            ShowPixel(now);
            return;
        }
        if (Math.Abs(now.X - _dragStart.X) + Math.Abs(now.Y - _dragStart.Y) > 4) _moved = true;
        Place(_scale, _offsetX + now.X - _dragStart.X, _offsetY + now.Y - _dragStart.Y);
        _dragStart = now;
    }

    private void OnMouseLeftUp(object sender, MouseButtonEventArgs e)
    {
        bool click = _canvas.IsMouseCaptured && !_moved;
        if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
        _canvas.Cursor = null;
        if (click) CopyPixel(e.GetPosition(_canvas));
    }

    private void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (_canvas.IsMouseCaptured) _canvas.ReleaseMouseCapture();
        _canvas.Cursor = null;
        _pixel.Text = string.Empty;
    }

    private (int X, int Y, int Index)? PixelAt(Point point)
    {
        if (!_fitted || _scale <= 0) return null;
        int x = (int)Math.Floor((point.X - _offsetX) / _scale);
        int y = (int)Math.Floor((point.Y - _offsetY) / _scale);
        return PixelProbe.Index(_data.Width, _data.Height, x, y) is { } index ? (x, y, index) : null;
    }

    private void ShowPixel(Point point)
    {
        if (PixelAt(point) is not { } pixel)
        {
            _pixel.Text = string.Empty;
            return;
        }
        var rgba = _data.Rgba;
        int i = pixel.Index;
        _pixel.Text = $"x {pixel.X}  y {pixel.Y}  {PixelProbe.Hex(rgba, i)}  r {rgba[i]}  g {rgba[i + 1]}  b {rgba[i + 2]}  a {rgba[i + 3]}    click to copy the hex value";
    }

    private void CopyPixel(Point point)
    {
        if (PixelAt(point) is not { } pixel) return;
        string hex = PixelProbe.Hex(_data.Rgba, pixel.Index);
        try
        {
            Clipboard.SetText(hex);
            SetStatus($"copied {hex}");
        }
        catch (Exception exception) when (exception is ExternalException)
        {
            SetStatus("failed to copy to clipboard");
        }
    }
}
