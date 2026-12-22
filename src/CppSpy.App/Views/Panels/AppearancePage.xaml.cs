using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CppSpy.App.Services;

namespace CppSpy.App.Views.Panels;

public partial class AppearancePage : SettingsPage
{
    private const string DefaultFont = "Default";
    private bool _refreshing;
    private bool _ready;

    public AppearancePage()
    {
        InitializeComponent();
        Swatches.Fill(ThemePalette.AccentPresets.Skip(1).Prepend(("Blue", "")), swatch => swatch.Background = new SolidColorBrush(ThemePalette.DefaultAccent));
        Swatches.Picked += hex => Host.SetAccent(hex);
        DensityBox.ItemsSource = LookResources.Densities.Select(density => density.Name).ToList();
        Loaded += OnLoaded;
        Unloaded += (_, _) => ThemeBus.Changed -= OnThemeChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ThemeBus.Changed -= OnThemeChanged;
        ThemeBus.Changed += OnThemeChanged;
        RefreshAll();
        _ = LoadFontsAsync();
    }

    private void RefreshAll()
    {
        var settings = AppSettings.Shared;
        _ready = false;
        CodeSize.Value = settings.CodeFontSize;
        CornerSlider.Value = settings.Corners;
        CornerText.Text = settings.Corners.ToString();
        DensityBox.SelectedItem = settings.Density;
        GlassSwitch.IsChecked = settings.GlassButtons;
        ButtonSlider.Value = settings.ButtonOpacity;
        ButtonText.Text = $"{settings.ButtonOpacity}%";
        _ready = true;
        RefreshModes();
        RefreshAccent();
        RefreshSchemes();
    }

    private async Task LoadFontsAsync()
    {
        var (all, code) = await Task.Run(InstalledFonts.Read);
        _ready = false;
        InterfaceFontBox.ItemsSource = all.Prepend(DefaultFont).ToList();
        InterfaceFontBox.SelectedItem = AppSettings.Shared.InterfaceFont ?? DefaultFont;
        CodeFontBox.ItemsSource = code.Prepend(DefaultFont).ToList();
        CodeFontBox.SelectedItem = AppSettings.Shared.CodeFont ?? DefaultFont;
        _ready = true;
    }

    private void RefreshAccent() => Swatches.Select(AppSettings.Shared.Accent == ThemePalette.AccentPresets[0].Hex ? null : AppSettings.Shared.Accent);

    private void OnThemeChanged() => RefreshSchemes();

    private void OnModeClick(object sender, RoutedEventArgs e)
    {
        Host.SetThemeMode((string)((Button)sender).Tag);
        RefreshModes();
    }

    private void RefreshModes()
    {
        foreach (var button in new[] { ModeSystem, ModeLight, ModeDark }) SetSelected(button, (string)button.Tag == AppSettings.Shared.Theme);
    }

    private async void OnFromPictureClick(object sender, RoutedEventArgs e)
    {
        await Host.SetAccentFromBackgroundAsync();
        RefreshAccent();
    }

    private void OnCustomAccentClick(object sender, RoutedEventArgs e)
    {
        Host.AskCustomAccent();
        RefreshAccent();
    }

    private void RefreshSchemes()
    {
        _refreshing = true;
        var names = CodeColorSchemes.All.Where(scheme => scheme.Dark == ThemeBus.IsDark).Select(scheme => scheme.Name).Distinct().ToList();
        SchemeBox.ItemsSource = names;
        SchemeBox.SelectedItem = names.Contains(CodeColorSchemes.Selected) ? CodeColorSchemes.Selected : CodeColorSchemes.DefaultName;
        _refreshing = false;
        RebuildSample();
    }

    private void OnSchemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || SchemeBox.SelectedItem is not string name) return;
        Host.SetCodeScheme(name);
        RebuildSample();
    }

    private void OnCodeSizeChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!_ready) return;
        CodeSizeText.Text = Math.Round(e.NewValue).ToString();
        AppSettings.Shared.CodeFontSize = Math.Round(e.NewValue);
        AppSettings.Shared.Save();
        CodeFontBus.Update();
        RebuildSample();
    }

    private void OnCodeFontChanged(object sender, SelectionChangedEventArgs e) => ChangeLook(CodeFontBox, (settings, font) => settings.CodeFont = font);

    private void OnInterfaceFontChanged(object sender, SelectionChangedEventArgs e) => ChangeLook(InterfaceFontBox, (settings, font) => settings.InterfaceFont = font);

    private void ChangeLook(ComboBox box, Action<AppSettings, string?> change)
    {
        if (box.SelectedItem is string font) ChangeLook(settings => change(settings, font == DefaultFont ? null : font));
    }

    private void ChangeLook(Action<AppSettings> change)
    {
        if (!_ready) return;
        Save(change);
        Host.ApplyInterfaceLook();
    }

    private void OnCornersChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        ChangeLook(settings => settings.Corners = (int)Math.Round(e.NewValue));
        if (_ready) CornerText.Text = AppSettings.Shared.Corners.ToString();
    }

    private void OnDensityChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DensityBox.SelectedItem is string density) ChangeLook(settings => settings.Density = density);
    }

    private void OnGlassClick(object sender, RoutedEventArgs e) => ChangeLook(settings => settings.GlassButtons = GlassSwitch.IsChecked == true);

    private void OnButtonOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        ChangeLook(settings => settings.ButtonOpacity = (int)Math.Round(e.NewValue));
        if (_ready) ButtonText.Text = $"{AppSettings.Shared.ButtonOpacity}%";
    }

    private void OnResetClick(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this), "Put the colours, fonts, corners, cursor and motion back to their defaults?", "Reset the look", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Host.ResetLook();
        RefreshAll();
        _ = LoadFontsAsync();
    }

    private void RebuildSample()
    {
        var scheme = CodeColorSchemes.For(ThemeBus.IsDark);
        CodeSizeText.Text = Math.Round(AppSettings.Shared.CodeFontSize).ToString();
        Sample.FontSize = AppSettings.Shared.CodeFontSize;
        Sample.Inlines.Clear();
        AddRun("// decode the header\n", scheme.Comment);
        AddRun("int", scheme.Keyword);
        AddRun(" count = ", scheme.Text);
        AddRun("42", scheme.Number);
        AddRun(";\n", scheme.Text);
        AddRun("string", scheme.Keyword);
        AddRun(" name = ", scheme.Text);
        AddRun("\"il2cpp\"", scheme.Str);
        AddRun(";\n", scheme.Text);
        AddRun("Load", scheme.Method);
        AddRun("(name);", scheme.Text);
    }

    private void AddRun(string text, Color color) => Sample.Inlines.Add(new Run(text) { Foreground = new SolidColorBrush(color) });
}
