using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace CppSpy.App.Services;

public static class ThemePalette
{
    public const string TextKey = "ThemeTextBrush";
    public const string MutedTextKey = "ThemeMutedTextBrush";
    public const string ControlKey = "ThemeControlBrush";
    public const string ControlHoverKey = "ThemeControlHoverBrush";
    public const string ControlPressedKey = "ThemeControlPressedBrush";
    public const string ControlBorderKey = "ThemeControlBorderBrush";
    public const string FieldKey = "ThemeFieldBrush";
    public const string FieldBorderKey = "ThemeFieldBorderBrush";
    public const string SurfaceKey = "ThemeSurfaceBrush";
    public const string PanelKey = "ThemePanelBrush";
    public const string OverlayKey = "ThemeOverlayBrush";
    public const string SelectionKey = "ThemeSelectionBrush";

    private static readonly (string Key, string Dark, string Light)[] Entries =
    {
        (TextKey, "#EBFFFFFF", "#F21B1B1F"),
        (MutedTextKey, "#B3FFFFFF", "#B31B1B1F"),
        (ControlKey, "#26FFFFFF", "#24000000"),
        (ControlHoverKey, "#22FFFFFF", "#22000000"),
        (ControlPressedKey, "#38FFFFFF", "#38000000"),
        (ControlBorderKey, "#59FFFFFF", "#66000000"),
        (FieldKey, "#33000000", "#D9FFFFFF"),
        (FieldBorderKey, "#55FFFFFF", "#88000000"),
        (SurfaceKey, "#F01A1D22", "#F4F6F7FA"),
        (PanelKey, "#40000000", "#B8FFFFFF"),
        (OverlayKey, "#99000000", "#66FFFFFF"),
        (SelectionKey, "#4D3B82D6", "#4D3B82D6"),
    };

    public static bool SystemUsesDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not 1;

    public static bool IsDark(ThemeMode mode) =>
        mode == ThemeMode.Dark || (mode != ThemeMode.Light && SystemUsesDark());

    public static void Apply(bool dark)
    {
        var resources = Application.Current.Resources;
        foreach (var (key, darkHex, lightHex) in Entries)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? darkHex : lightHex));
            brush.Freeze();
            resources[key] = brush;
        }
        ThemeBus.Update();
    }
}
