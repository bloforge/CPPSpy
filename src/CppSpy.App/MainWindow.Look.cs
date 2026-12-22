using System.Windows.Input;
using CppSpy.App.Services;

namespace CppSpy.App;

public partial class MainWindow
{
    internal void ApplyInterfaceLook()
    {
        LookResources.Apply();
        PointerStyle.Apply();
        ThemePalette.ApplyButtons(ThemeBus.IsDark, _settings.ButtonOpacity);
        Glass.SetStrength(_settings.ButtonOpacity, this);
        Glass.ShowOnButtons(_settings.GlassButtons, this);
        ApplyVideoSpeed();
    }

    internal void ApplyVideoSpeed() => WallpaperVideo.SpeedRatio = Math.Clamp(_settings.VideoSpeed, 25, 200) / 100.0;

    internal void ResetLook()
    {
        var defaults = new AppSettings();
        _settings.CodeFont = defaults.CodeFont;
        _settings.CodeFontSize = defaults.CodeFontSize;
        _settings.InterfaceFont = defaults.InterfaceFont;
        _settings.Corners = defaults.Corners;
        _settings.Density = defaults.Density;
        _settings.GlassButtons = defaults.GlassButtons;
        _settings.ButtonOpacity = defaults.ButtonOpacity;
        _settings.CursorStyle = defaults.CursorStyle;
        _settings.CursorFile = defaults.CursorFile;
        _settings.CursorSize = defaults.CursorSize;
        _settings.CursorColor = defaults.CursorColor;
        _settings.ClickRipple = defaults.ClickRipple;
        _settings.HoverEffect = defaults.HoverEffect;
        _settings.PressEffect = defaults.PressEffect;
        _settings.TabFade = defaults.TabFade;
        _settings.MotionSpeed = defaults.MotionSpeed;
        _settings.Accent = defaults.Accent;
        SetCodeScheme(defaults.CodeScheme);
        SetThemeMode(defaults.Theme);
        ApplyInterfaceLook();
        CodeFontBus.Update();
    }

    internal void ImportLook(SharedLook look, IReadOnlyCollection<string> installedFonts)
    {
        look.ApplyTo(_settings, installedFonts);
        _settings.Wallpaper = null;
        _settings.Save();
        SetCodeScheme(_settings.CodeScheme);
        SetThemeMode(_settings.Theme);
        ApplyBackground();
        ApplyInterfaceLook();
        CodeFontBus.Update();
    }

    private void RippleAt(MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left) Ripple.Show(e.GetPosition(Ripple));
    }
}
