using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace CppSpy.App.AssetViews;

public sealed class VideoPlayerPanel : Grid, IDisposable
{
    private readonly string _path;
    private readonly MediaElement _media = new()
    {
        LoadedBehavior = MediaState.Manual,
        UnloadedBehavior = MediaState.Manual,
        Stretch = Stretch.Uniform,
        Volume = 1,
        MinHeight = 160,
        MaxHeight = 480,
        Margin = new Thickness(0, 0, 0, 6),
    };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly TextBlock _summary = new() { Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap };
    private readonly Button _play = new() { Content = "play", Width = 70, Margin = new Thickness(0, 0, 6, 0) };
    private readonly Button _stop = new() { Content = "stop", Width = 60, Margin = new Thickness(0, 0, 12, 0) };
    private readonly CheckBox _loop = new() { Content = "loop", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
    private readonly TextBlock _time = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
    private readonly Slider _volume = new() { Minimum = 0, Maximum = 1, Value = 1, Width = 120, VerticalAlignment = VerticalAlignment.Center };
    private readonly Slider _seek = new() { Minimum = 0, Margin = new Thickness(0, 6, 0, 0) };
    private bool _playing;
    private bool _syncing;
    private bool _disposed;

    public VideoPlayerPanel(string path, string summary)
    {
        _path = path;
        Margin = new Thickness(4);
        _summary.Text = summary;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Children.Add(_summary);
        Grid.SetRow(_media, 1);
        Children.Add(_media);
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
        _time.Text = FormatTime(0, 0);
        Wire();
        Unloaded += (_, _) => Dispose();
        _media.Source = new Uri(path, UriKind.Absolute);
        _timer.Start();
    }

    private void Wire()
    {
        _play.Click += (_, _) => TogglePlay();
        _stop.Click += (_, _) => StopPlayback();
        _volume.ValueChanged += (_, e) => _media.Volume = e.NewValue;
        _seek.ValueChanged += (_, e) =>
        {
            if (!_syncing && _media.NaturalDuration.HasTimeSpan) _media.Position = TimeSpan.FromSeconds(e.NewValue);
        };
        _media.MediaOpened += (_, _) => OnOpened();
        _media.MediaEnded += (_, _) => OnEnded();
        _media.MediaFailed += (_, _) => _summary.Text = "could not play this clip. the video can still be saved";
        _timer.Tick += (_, _) => Tick();
    }

    private void OnOpened()
    {
        if (_media.NaturalDuration.HasTimeSpan) _seek.Maximum = Math.Max(_media.NaturalDuration.TimeSpan.TotalSeconds, 0.001);
    }

    private void OnEnded()
    {
        if (_loop.IsChecked == true)
        {
            _media.Position = TimeSpan.Zero;
            _media.Play();
            return;
        }
        _playing = false;
        _play.Content = "play";
    }

    private void TogglePlay()
    {
        if (_playing)
        {
            _media.Pause();
            _playing = false;
            _play.Content = "play";
            return;
        }
        _media.Play();
        _playing = true;
        _play.Content = "pause";
    }

    private void StopPlayback()
    {
        _media.Stop();
        _media.Position = TimeSpan.Zero;
        _playing = false;
        _play.Content = "play";
    }

    private void Tick()
    {
        double total = _media.NaturalDuration.HasTimeSpan ? _media.NaturalDuration.TimeSpan.TotalSeconds : 0;
        double position = _media.Position.TotalSeconds;
        _syncing = true;
        _seek.Value = Math.Min(position, _seek.Maximum);
        _syncing = false;
        _time.Text = FormatTime(position, total);
    }

    private static string FormatTime(double position, double total) => $"{FormatSeconds(position)} / {FormatSeconds(total)}";

    private static string FormatSeconds(double seconds) =>
        TimeSpan.FromSeconds(Math.Max(seconds, 0)).ToString(@"mm\:ss\.f", CultureInfo.InvariantCulture);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _timer.Stop();
        _media.Stop();
        _media.Close();
        _media.Source = null;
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
