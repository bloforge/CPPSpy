using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using CppSpy.App.Services;

namespace CppSpy.App.Views.Panels;

public sealed class SwatchBar : WrapPanel
{
    private const double Side = 26;

    public event Action<string>? Picked;

    public void Fill(IEnumerable<(string Name, string Hex)> colors, Action<Button> paintEmpty)
    {
        foreach (var (name, hex) in colors)
        {
            var swatch = new Button { Style = (Style)FindResource("Swatch"), Width = Side, Height = Side, Margin = new Thickness(0, 0, 8, 0), Tag = hex };
            AutomationProperties.SetName(swatch, name);
            if (PremadeThemes.ParseColor(hex) is { } color) swatch.Background = new SolidColorBrush(color);
            else paintEmpty(swatch);
            swatch.Click += (_, _) =>
            {
                Select(hex);
                Picked?.Invoke(hex);
            };
            Children.Add(swatch);
        }
    }

    public void Select(string? hex)
    {
        foreach (var swatch in Children.OfType<Button>())
        {
            bool selected = string.Equals((string)swatch.Tag, hex ?? "", StringComparison.OrdinalIgnoreCase);
            swatch.SetResourceReference(Control.BorderBrushProperty, selected ? ThemePalette.TextKey : ThemePalette.ControlBorderKey);
            swatch.BorderThickness = new Thickness(selected ? 2 : 1);
        }
    }
}
