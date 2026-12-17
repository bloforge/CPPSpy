using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using CppSpy.App.Services;

namespace CppSpy.App.Views.Panels;

public partial class AppearancePage : SettingsPage
{
    private bool _refreshing;
    private bool _ready;

    public AppearancePage()
    {
        InitializeComponent();
        BuildSwatches();
        CodeSize.Value = AppSettings.Shared.CodeFontSize;
        _ready = true;
        Loaded += OnLoaded;
        Unloaded += (_, _) => ThemeBus.Changed -= OnThemeChanged;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ThemeBus.Changed -= OnThemeChanged;
        ThemeBus.Changed += OnThemeChanged;
        RefreshModes();
        RefreshAccent();
        RefreshSchemes();
    }

    private void OnThemeChanged() => RefreshSchemes();

    private void BuildSwatches()
    {
        foreach (var (name, hex) in ThemePalette.AccentPresets.Prepend(("Default", "")))
        {
            var swatch = new Button
            {
                Style = (Style)FindResource("PanelButton"),
                Width = 24,
                Height = 24,
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush(PremadeThemes.ParseColor(hex) ?? ThemePalette.DefaultAccent),
                Tag = hex,
            };
            AutomationProperties.SetName(swatch, name);
            swatch.Click += (_, _) =>
            {
                Host.SetAccent(hex);
                RefreshAccent();
            };
            Swatches.Children.Add(swatch);
        }
    }

    private void OnModeClick(object sender, RoutedEventArgs e)
    {
        Host.SetThemeMode((string)((Button)sender).Tag);
        RefreshModes();
    }

    private void RefreshModes()
    {
        foreach (var button in new[] { ModeSystem, ModeLight, ModeDark }) Select(button, (string)button.Tag == AppSettings.Shared.Theme);
    }

    private void RefreshAccent()
    {
        foreach (var swatch in Swatches.Children.OfType<Button>())
            Select(swatch, (string)swatch.Tag == (AppSettings.Shared.Accent ?? ""));
    }

    private static void Select(Button button, bool selected)
    {
        button.SetResourceReference(Control.BorderBrushProperty, selected ? ThemePalette.TextKey : ThemePalette.ControlBorderKey);
        button.BorderThickness = new Thickness(selected ? 2 : 1);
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
        CodeSizeText.Text = Math.Round(e.NewValue).ToString();
        if (!_ready) return;
        AppSettings.Shared.CodeFontSize = Math.Round(e.NewValue);
        AppSettings.Shared.Save();
        RebuildSample();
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
