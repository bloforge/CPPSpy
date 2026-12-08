using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CppSpy.App.AssetViews;

public sealed class SoundPlayerPanel : Grid, IDisposable
{
    private readonly string _path;
    private readonly float[] _peaks;
    private readonly MediaPlayer _player = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly TextBlock _summary = new() { Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
    private readonly Canvas _canvas = new() { Height = 120, Background = Brushes.Transparent, Margin = new Thickness(0, 0, 0, 6) };
    private readonly Path _wave = new() { Stroke = SystemColors.ControlTextBrush, StrokeThickness = 1 };
    private readonly Rectangle _head = new() { Width = 2, Fill = SystemColors.HighlightBrush };
    private readonly Button _play = new() { Content = "play", Width = 70, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _stop = new() { Content = "stop", Width = 60, Margin = new Thickness(0, 0, 12, 0) };
    private readonly CheckBox _loop = new() { Content = "loop", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBlock _time = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 1, Value = 1, Width = 120, VerticalAlignment = VerticalAlignment.Center };
    private readonly Slider _seek = new() { Minimum = 0, Margin = new Thickness(0, 6, 0, 0) };
    private bool _playing;
    private bool _syncing;
    private bool _disposed;

    public SoundPlayerPanel(string path, float[] peaks, double seconds, string summary)
    {
        _path = path;
        _peaks = peaks;
        Margin = new Thickness(4);
        _seek.Maximum = Math.Max(seconds, 0.001);
        _summary.Text = summary;
        _time.Text = FormatTime(0, seconds);
        BuildLayout();
        Wire();
        Unloaded += (_, _) => Dispose();
        _player.Open(new Uri(path, UriKind.Absolute));
        _timer.Start();
    }

    private void BuildLayout()
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(_summary);
        Grid.SetRow(_summary, 0);
        _canvas.Children.Add(_wave);
        _canvas.Children.Add(_head);
        Grid.SetRow(_canvas, 1);
        Children.Add(_canvas);
        var controls = new StackPanel { Orientation = Orientation.Horizontal };
        controls.Children.Add(_play);
        controls.Children.Add(_stop);
        controls.Children.Add(_loop);
        controls.Children.Add(_time);
        controls.Children.Add(new TextBlock { Text = "volume", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        controls.Children.Add(_volume);
        Grid.SetRow(controls, 2);
        Children.Add(controls);
        Grid.SetRow(_seek, 3);
        Children.Add(_seek);
    }

    private void Wire()
    {
        _play.Click += (_, _) => TogglePlay();
        _stop.Click += (_, _) => StopPlayback();
        _volume.ValueChanged += (_, e) => _player.Volume = e.NewValue;
        _seek.ValueChanged += (_, e) =>
        {
            if (!_syncing && _player.NaturalDuration.HasTimeSpan) _player.Position = TimeSpan.FromSeconds(e.NewValue);
        };
        _canvas.SizeChanged += (_, _) => DrawWave();
        _canvas.MouseLeftButtonDown += OnCanvasClick;
        _player.MediaOpened += (_, _) => OnOpened();
        _player.MediaEnded += (_, _) => OnEnded();
        _player.MediaFailed += (_, _) => _summary.Text = "could not play this clip";
        _timer.Tick += (_, _) => Tick();
    }

    private void OnOpened()
    {
        if (_player.NaturalDuration.HasTimeSpan) _seek.Maximum = Math.Max(_player.NaturalDuration.TimeSpan.TotalSeconds, 0.001);
    }

    private void OnEnded()
    {
        if (_loop.IsChecked == true)
        {
            _player.Position = TimeSpan.Zero;
            _player.Play();
            return;
        }
        _playing = false;
        _play.Content = "play";
    }

    private void TogglePlay()
    {
        if (_playing)
        {
            _player.Pause();
            _playing = false;
            _play.Content = "play";
            return;
        }
        _player.Play();
        _playing = true;
        _play.Content = "pause";
    }

    private void StopPlayback()
    {
        _player.Stop();
        _player.Position = TimeSpan.Zero;
        _playing = false;
        _play.Content = "play";
    }

    private void OnCanvasClick(object sender, MouseButtonEventArgs e)
    {
        if (!_player.NaturalDuration.HasTimeSpan || _canvas.ActualWidth <= 0) return;
        double fraction = Math.Clamp(e.GetPosition(_canvas).X / _canvas.ActualWidth, 0, 1);
        _player.Position = TimeSpan.FromSeconds(fraction * _player.NaturalDuration.TimeSpan.TotalSeconds);
    }

    private void Tick()
    {
        if (!_player.NaturalDuration.HasTimeSpan) return;
        double total = _player.NaturalDuration.TimeSpan.TotalSeconds;
        double position = _player.Position.TotalSeconds;
        _syncing = true;
        _seek.Value = Math.Min(position, _seek.Maximum);
        _syncing = false;
        _time.Text = FormatTime(position, total);
        double fraction = total > 0 ? Math.Clamp(position / total, 0, 1) : 0;
        Canvas.SetLeft(_head, fraction * _canvas.ActualWidth);
        Canvas.SetTop(_head, 0);
        _head.Height = _canvas.ActualHeight;
    }

    private void DrawWave()
    {
        double width = _canvas.ActualWidth;
        double height = _canvas.ActualHeight;
        if (width <= 0 || height <= 0 || _peaks.Length == 0) return;
        double middle = height / 2;
        var geometry = new StreamGeometry();
        using (var context = geometry.Open())
        {
            for (int i = 0; i < _peaks.Length; i++)
            {
                double x = (i + 0.5) * width / _peaks.Length;
                double half = Math.Max(_peaks[i] * middle, 0.5);
                context.BeginFigure(new Point(x, middle - half), false, false);
                context.LineTo(new Point(x, middle + half), true, false);
            }
        }
        geometry.Freeze();
        _wave.Data = geometry;
        _head.Height = height;
    }

    private static string FormatTime(double position, double total) =>
        $"{FormatSeconds(position)} / {FormatSeconds(total)}";

    private static string FormatSeconds(double seconds) =>
        TimeSpan.FromSeconds(Math.Max(seconds, 0)).ToString(@"mm\:ss\.f", System.Globalization.CultureInfo.InvariantCulture);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _player.Stop();
        _player.Close();
        DeleteFile();
    }

    private void DeleteFile()
    {
        try
        {
            System.IO.File.Delete(_path);
        }
        catch (Exception exception) when (exception is System.IO.IOException or UnauthorizedAccessException)
        {
        }
    }
}
