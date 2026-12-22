using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.App.Services;

namespace CppSpy.App.Views.Panels;

public partial class BackgroundPage : SettingsPage
{
    private const double ThumbWidth = 192;
    private const double ThumbHeight = 108;

    private readonly List<(PremadeTheme Theme, Image Image, Button Button)> _tiles = new();
    private int _generation;
    private bool _ready;

    public BackgroundPage()
    {
        InitializeComponent();
        BuildTiles();
        StarSwatches.Fill(PremadeThemes.StarColors, swatch => swatch.SetResourceReference(BackgroundProperty, ThemePalette.MutedTextKey));
        StarSwatches.Picked += hex => Host.SetStarColor(hex);
        Loaded += (_, _) => Refresh();
    }

    private void BuildTiles()
    {
        foreach (var group in PremadeThemes.All.GroupBy(theme => theme.Group))
        {
            Tiles.Children.Add(new TextBlock
            {
                Text = group.Key,
                Style = (Style)FindResource("SettingHint"),
                Margin = new Thickness(0, 2, 0, 6),
            });
            var panel = new WrapPanel();
            foreach (var theme in group)
            {
                var image = new Image { Width = 160, Height = 90, Stretch = Stretch.UniformToFill };
                var button = new Button
                {
                    Style = (Style)FindResource("Tile"),
                    Content = new StackPanel
                    {
                        Children =
                        {
                            image,
                            new TextBlock { Text = theme.Name, FontSize = 12, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center },
                        },
                    },
                };
                button.Click += (_, _) =>
                {
                    Host.SetBackground(theme.Name);
                    RefreshSelections();
                };
                _tiles.Add((theme, image, button));
                panel.Children.Add(button);
            }
            Tiles.Children.Add(panel);
        }
        _ = LoadThumbnailsAsync(++_generation);
    }

    private async Task LoadThumbnailsAsync(int generation)
    {
        foreach (var (theme, image, _) in _tiles.ToList())
        {
            var thumb = await Task.Run(() => Decode(theme.ThumbSource));
            if (generation != _generation) return;
            if (thumb is not null) image.Source = thumb;
        }
    }

    private static BitmapSource? Decode(string packUri)
    {
        try
        {
            var info = Application.GetResourceStream(new Uri(packUri, UriKind.Absolute));
            if (info is null) return null;
            using var stream = info.Stream;
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            double scale = Math.Min(ThumbWidth / frame.PixelWidth, ThumbHeight / frame.PixelHeight);
            var thumb = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
            thumb.Freeze();
            return thumb;
        }
        catch (Exception exception) when (exception is IOException or NotSupportedException or UriFormatException or ArgumentException)
        {
            return null;
        }
    }

    private void Refresh()
    {
        _ready = false;
        BlurSwitch.IsChecked = AppSettings.Shared.WallpaperBlur;
        IntensitySlider.Value = AppSettings.Shared.WallpaperIntensity;
        DimSlider.Value = AppSettings.Shared.WallpaperDim;
        PanelSlider.Value = Host.PanelOpacityNow;
        VideoSlider.Value = AppSettings.Shared.VideoSpeed;
        _ready = true;
        ShowLookText();
        RefreshSelections();
    }

    private void RefreshSelections()
    {
        foreach (var (theme, _, button) in _tiles)
            SetSelected(button, theme.Name == AppSettings.Shared.BackgroundTheme && AppSettings.Shared.Wallpaper is null);
        StarSwatches.Select(AppSettings.Shared.StarColor);
        RemoveButton.IsEnabled = AppSettings.Shared.Wallpaper is not null;
    }

    private void OnChooseClick(object sender, RoutedEventArgs e)
    {
        Host.ChooseWallpaper();
        RefreshSelections();
    }

    private void OnRemoveClick(object sender, RoutedEventArgs e)
    {
        Host.RemoveWallpaper();
        RefreshSelections();
    }

    private void OnBlurClick(object sender, RoutedEventArgs e)
    {
        if (_ready) ApplyLook();
    }

    private void OnLookSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        ShowLookText();
        ApplyLook();
    }

    private void OnVideoSpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        ShowLookText();
        Save(settings => settings.VideoSpeed = (int)Math.Round(e.NewValue));
        Host.ApplyVideoSpeed();
    }

    private void ShowLookText()
    {
        IntensityText.Text = $"{Math.Round(IntensitySlider.Value)}%";
        DimText.Text = $"{Math.Round(DimSlider.Value)}%";
        PanelText.Text = $"{Math.Round(PanelSlider.Value)}%";
        VideoText.Text = $"{Math.Round(VideoSlider.Value)}%";
    }

    private void ApplyLook() =>
        Host.SetWallpaperLook(BlurSwitch.IsChecked == true, (int)Math.Round(IntensitySlider.Value), (int)Math.Round(DimSlider.Value), (int)Math.Round(PanelSlider.Value));
}
