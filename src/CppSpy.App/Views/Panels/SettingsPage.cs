using System.Windows;
using System.Windows.Controls;
using CppSpy.App.Services;

namespace CppSpy.App.Views.Panels;

public class SettingsPage : UserControl
{
    public MainWindow Host { get; set; } = null!;

    public int Filter(string query) => ((Panel)Content).Children.OfType<SettingSection>().Sum(section => section.Filter(query.Trim()));

    protected static void SetSelected(Button button, bool selected, string selectedKey = ThemePalette.AccentKey)
    {
        button.SetResourceReference(BorderBrushProperty, selected ? selectedKey : ThemePalette.ControlBorderKey);
        button.BorderThickness = new Thickness(selected ? 2 : 1);
    }

    protected static void Save(Action<AppSettings> change)
    {
        change(AppSettings.Shared);
        AppSettings.Shared.Save();
    }
}
