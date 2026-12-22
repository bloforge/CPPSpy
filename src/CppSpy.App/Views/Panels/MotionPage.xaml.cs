using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using CppSpy.App.Dialogs;
using CppSpy.App.Services;
using Microsoft.Win32;

namespace CppSpy.App.Views.Panels;

public partial class MotionPage : SettingsPage
{
    private static readonly (string Name, string Hex)[] CursorColors = { ("Accent", ""), ("White", "#FFFFFF"), ("Black", "#101010"), ("Gold", "#FFC857"), ("Red", "#FF5C5C") };
    private readonly Dictionary<string, (Button Button, Image? Picture)> _tiles = new(StringComparer.Ordinal);
    private bool _ready;

    public MotionPage()
    {
        InitializeComponent();
        AddTile(CursorShapes.Windows, "Windows", drawn: false);
        foreach (string shape in CursorShapes.Drawn) AddTile(shape, shape, drawn: true);
        AddTile(CursorShapes.File, "From file...", drawn: false);
        CursorSwatches.Fill(CursorColors, swatch => swatch.SetResourceReference(BackgroundProperty, ThemePalette.AccentKey));
        CursorSwatches.Picked += hex => Change(settings => settings.CursorColor = hex.Length == 0 ? null : hex);
        HoverBox.ItemsSource = HoverMotion.Effects;
        Loaded += (_, _) =>
        {
            ThemeBus.Changed -= Refresh;
            ThemeBus.Changed += Refresh;
            Refresh();
        };
        Unloaded += (_, _) => ThemeBus.Changed -= Refresh;
    }

    private void AddTile(string style, string title, bool drawn)
    {
        var picture = drawn ? new Image { Width = 40, Height = 40 } : null;
        var glyph = new TextBlock { Text = style == CursorShapes.File ? "\uE8E5" : "\uE962", Style = (Style)FindResource("Icon"), FontSize = 24, Height = 40, HorizontalAlignment = HorizontalAlignment.Center, Padding = new Thickness(0, 8, 0, 0) };
        var button = new Button
        {
            Style = (Style)FindResource("Tile"),
            Width = 84,
            Content = new StackPanel { Children = { (UIElement?)picture ?? glyph, new TextBlock { Text = title, FontSize = 12, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Center } } },
        };
        button.Click += (_, _) => PickStyle(style);
        _tiles[style] = (button, picture);
        CursorTiles.Children.Add(button);
    }

    private void Refresh()
    {
        var settings = AppSettings.Shared;
        _ready = false;
        foreach (var (style, (button, picture)) in _tiles)
        {
            SetSelected(button, style == settings.CursorStyle);
            if (picture is not null) picture.Source = new DrawingImage(CursorShapes.Draw(style, PointerStyle.ColorNow, link: false));
        }
        CursorSwatches.Select(settings.CursorColor);
        CursorSizeSlider.Value = settings.CursorSize;
        RippleSwitch.IsChecked = settings.ClickRipple;
        HoverBox.SelectedItem = settings.HoverEffect;
        PressSwitch.IsChecked = settings.PressEffect;
        TabFadeSwitch.IsChecked = settings.TabFade;
        SpeedSlider.Value = settings.MotionSpeed;
        CursorSizeText.Text = $"{settings.CursorSize} px";
        SpeedText.Text = $"{settings.MotionSpeed} ms";
        _ready = true;
    }

    private void Change(Action<AppSettings> change)
    {
        if (!_ready) return;
        Save(change);
        PointerStyle.Apply();
        Refresh();
    }

    private void PickStyle(string style)
    {
        if (style != CursorShapes.File)
        {
            Change(settings => settings.CursorStyle = style);
            return;
        }
        var dialog = new OpenFileDialog { Title = "Choose a Cursor", Filter = "Cursors and pictures|*.cur;*.ani;*.png|All files|*.*" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        var (previousStyle, previousFile) = (AppSettings.Shared.CursorStyle, AppSettings.Shared.CursorFile);
        AppSettings.Shared.CursorStyle = style;
        AppSettings.Shared.CursorFile = dialog.FileName;
        if (PointerStyle.Apply() is { } error)
        {
            MessageBox.Show(Window.GetWindow(this), error, "Cannot use cursor", MessageBoxButton.OK, MessageBoxImage.Warning);
            (AppSettings.Shared.CursorStyle, AppSettings.Shared.CursorFile) = (previousStyle, previousFile);
            PointerStyle.Apply();
        }
        AppSettings.Shared.Save();
        Refresh();
    }

    private void OnCustomCursorColorClick(object sender, RoutedEventArgs e)
    {
        string? hex = InputDialog.Ask(Window.GetWindow(this), "Cursor Colour", "hex colour", AppSettings.Shared.CursorColor ?? "#FFFFFF",
            "for example #FFC857", text => PremadeThemes.ParseColor(text.Trim()) is null ? "use a hex colour like #FFC857" : null);
        if (hex is not null) Change(settings => settings.CursorColor = hex.Trim());
    }

    private void OnCursorSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => Change(settings => settings.CursorSize = (int)Math.Round(e.NewValue));

    private void OnRippleClick(object sender, RoutedEventArgs e) => Change(settings => settings.ClickRipple = RippleSwitch.IsChecked == true);

    private void OnHoverChanged(object sender, SelectionChangedEventArgs e)
    {
        if (HoverBox.SelectedItem is string effect) Change(settings => settings.HoverEffect = effect);
    }

    private void OnPressClick(object sender, RoutedEventArgs e) => Change(settings => settings.PressEffect = PressSwitch.IsChecked == true);

    private void OnTabFadeClick(object sender, RoutedEventArgs e) => Change(settings => settings.TabFade = TabFadeSwitch.IsChecked == true);

    private void OnSpeedChanged(object sender, RoutedPropertyChangedEventArgs<double> e) => Change(settings => settings.MotionSpeed = (int)Math.Round(e.NewValue));
}
