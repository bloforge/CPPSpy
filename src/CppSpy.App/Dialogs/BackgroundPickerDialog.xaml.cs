using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CppSpy.App.Services;

namespace CppSpy.App.Dialogs;

public partial class BackgroundPickerDialog : Window
{
    private const double ThumbWidth = 192;
    private const double ThumbHeight = 108;

    private readonly Action<string> _choose;

    private BackgroundPickerDialog(string current, Action<string> choose)
    {
        InitializeComponent();
        _choose = choose;
        var tiles = new List<(PremadeTheme Theme, Image Image)>();
        foreach (var group in PremadeThemes.All.GroupBy(theme => theme.Group))
        {
            Groups.Children.Add(new TextBlock { Text = group.Key, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 6) });
            var panel = new WrapPanel();
            foreach (var theme in group)
            {
                var image = new Image { Width = ThumbWidth, Height = ThumbHeight, Stretch = Stretch.UniformToFill };
                tiles.Add((theme, image));
                panel.Children.Add(Tile(theme, image, theme.Name == current));
            }
            Groups.Children.Add(panel);
        }
        _ = LoadThumbnailsAsync(tiles);
    }

    public static void Ask(Window owner, string current, Action<string> choose)
    {
        var dialog = new BackgroundPickerDialog(current, choose) { Owner = owner };
        dialog.ShowDialog();
    }

    private Button Tile(PremadeTheme theme, Image image, bool selected)
    {
        var button = new Button
        {
            Margin = new Thickness(0, 0, 10, 10),
            Padding = new Thickness(4),
            BorderThickness = new Thickness(selected ? 2 : 1),
            BorderBrush = selected ? (Brush)Application.Current.FindResource(ThemePalette.TextKey) : null,
            Content = new StackPanel
            {
                Children =
                {
                    image,
                    new TextBlock { Text = theme.Name, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center },
                },
            },
        };
        button.Click += (_, _) =>
        {
            _choose(theme.Name);
            Close();
        };
        return button;
    }

    private static async Task LoadThumbnailsAsync(List<(PremadeTheme Theme, Image Image)> tiles)
    {
        foreach (var (theme, image) in tiles)
        {
            var thumb = await Task.Run(() => Decode(theme.ThumbSource));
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
}
