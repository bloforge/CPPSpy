using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace CppSpy.App.Services;

public static class ThemePalette
{
    public const string TextKey = "ThemeTextBrush";
    public const string MutedTextKey = "ThemeMutedTextBrush";
    public const string ControlKey = "ThemeControlBrush";
    public const string ButtonKey = "ThemeButtonBrush";
    public const string ButtonBorderKey = "ThemeButtonBorderBrush";
    public const string ControlHoverKey = "ThemeControlHoverBrush";
    public const string ControlPressedKey = "ThemeControlPressedBrush";
    public const string ControlBorderKey = "ThemeControlBorderBrush";
    public const string CardKey = "ThemeCardBrush";
    public const string FieldKey = "ThemeFieldBrush";
    public const string FieldBorderKey = "ThemeFieldBorderBrush";
    public const string SurfaceKey = "ThemeSurfaceBrush";
    public const string PanelKey = "ThemePanelBrush";
    public const string OverlayKey = "ThemeOverlayBrush";
    public const string SelectionKey = "ThemeSelectionBrush";
    public const string AccentKey = "ThemeAccentBrush";

    private const double ButtonTint = 0x40, ButtonEdgeLow = 0x1C, ButtonEdgeHigh = 0x60;

    public static readonly Color DefaultAccent = Color.FromRgb(0x4C, 0x9E, 0xEB);

    public static readonly (string Name, string Hex)[] AccentPresets =
    {
        ("Blue", "#4C9EEB"),
        ("Teal", "#2EC4B6"),
        ("Green", "#6BCB77"),
        ("Amber", "#F4B400"),
        ("Rose", "#FF6F91"),
        ("Violet", "#9B7BFF"),
    };

    private static readonly (string Key, string Dark, string Light)[] Entries =
    {
        (TextKey, "#EBFFFFFF", "#F21B1B1F"),
        (MutedTextKey, "#B3FFFFFF", "#B31B1B1F"),
        (ControlKey, "#18FFFFFF", "#18000000"),
        (ControlHoverKey, "#18FFFFFF", "#16000000"),
        (ControlPressedKey, "#2AFFFFFF", "#2A000000"),
        (ControlBorderKey, "#38FFFFFF", "#44000000"),
        (CardKey, "#12FFFFFF", "#B3FFFFFF"),
        (FieldKey, "#33000000", "#D9FFFFFF"),
        (FieldBorderKey, "#55FFFFFF", "#88000000"),
        (SurfaceKey, "#F01A1D22", "#F4F6F7FA"),
        (PanelKey, "#B8000000", "#B8FFFFFF"),
        (OverlayKey, "#99000000", "#66FFFFFF"),
    };

    public static bool SystemUsesDark() =>
        Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) is not 1;

    public static bool IsDark(ThemeMode mode) =>
        mode == ThemeMode.Dark || (mode != ThemeMode.Light && SystemUsesDark());

    public static void Apply(bool dark, Color accent)
    {
        var resources = Application.Current.Resources;
        foreach (var (key, darkHex, lightHex) in Entries)
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(dark ? darkHex : lightHex));
            brush.Freeze();
            resources[key] = brush;
        }
        resources[AccentKey] = Frozen(accent);
        resources[SelectionKey] = Frozen(Color.FromArgb(0x4D, accent.R, accent.G, accent.B));
        ApplyButtons(dark, AppSettings.Shared.ButtonOpacity);
        CodeColorSchemes.ApplyBrushes(dark);
        ThemeBus.Update();
    }

    public static void ApplyButtons(bool dark, int opacity)
    {
        double strength = Math.Clamp(opacity, 0, 100) / 100.0;
        var tint = dark ? Colors.White : Colors.Black;
        var resources = Application.Current.Resources;
        resources[ButtonKey] = Frozen(Color.FromArgb((byte)(ButtonTint * strength), tint.R, tint.G, tint.B));
        resources[ButtonBorderKey] = Frozen(Color.FromArgb((byte)(ButtonEdgeLow + (ButtonEdgeHigh - ButtonEdgeLow) * strength), tint.R, tint.G, tint.B));
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
