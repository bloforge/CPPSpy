namespace CppSpy.App.Services;

public sealed record SharedLook
{
    public const string FileKind = "cppspy settings";

    public string Kind { get; init; } = "";
    public string? Theme { get; init; }
    public string? Accent { get; init; }
    public string? CodeScheme { get; init; }
    public string? CodeFont { get; init; }
    public double? CodeFontSize { get; init; }
    public string? InterfaceFont { get; init; }
    public int? Corners { get; init; }
    public string? Density { get; init; }
    public bool? GlassButtons { get; init; }
    public int? ButtonOpacity { get; init; }
    public string? CursorStyle { get; init; }
    public int? CursorSize { get; init; }
    public string? CursorColor { get; init; }
    public bool? ClickRipple { get; init; }
    public string? HoverEffect { get; init; }
    public bool? PressEffect { get; init; }
    public bool? TabFade { get; init; }
    public int? MotionSpeed { get; init; }
    public string? BackgroundTheme { get; init; }
    public bool? WallpaperBlur { get; init; }
    public int? WallpaperIntensity { get; init; }
    public int? WallpaperDim { get; init; }
    public int? PanelOpacity { get; init; }
    public int? VideoSpeed { get; init; }
    public string? StarColor { get; init; }

    public static SharedLook From(AppSettings settings) => new()
    {
        Kind = FileKind,
        Theme = settings.Theme,
        Accent = settings.Accent,
        CodeScheme = settings.CodeScheme,
        CodeFont = settings.CodeFont,
        CodeFontSize = settings.CodeFontSize,
        InterfaceFont = settings.InterfaceFont,
        Corners = settings.Corners,
        Density = settings.Density,
        GlassButtons = settings.GlassButtons,
        ButtonOpacity = settings.ButtonOpacity,
        CursorStyle = settings.CursorStyle == CursorShapes.File ? CursorShapes.Windows : settings.CursorStyle,
        CursorSize = settings.CursorSize,
        CursorColor = settings.CursorColor,
        ClickRipple = settings.ClickRipple,
        HoverEffect = settings.HoverEffect,
        PressEffect = settings.PressEffect,
        TabFade = settings.TabFade,
        MotionSpeed = settings.MotionSpeed,
        BackgroundTheme = settings.BackgroundTheme,
        WallpaperBlur = settings.WallpaperBlur,
        WallpaperIntensity = settings.WallpaperIntensity,
        WallpaperDim = settings.WallpaperDim,
        PanelOpacity = settings.PanelOpacity,
        VideoSpeed = settings.VideoSpeed,
        StarColor = settings.StarColor,
    };

    public void ApplyTo(AppSettings settings, IReadOnlyCollection<string> installedFonts)
    {
        var defaults = new AppSettings();
        settings.Theme = Known(Theme, new[] { "System", "Light", "Dark" }) ?? defaults.Theme;
        settings.Accent = Color(Accent);
        settings.CodeScheme = Known(CodeScheme, CodeColorSchemes.Names) ?? defaults.CodeScheme;
        settings.CodeFont = Known(CodeFont, installedFonts);
        settings.CodeFontSize = CodeFontSize is >= 9 and <= 24 ? CodeFontSize.Value : defaults.CodeFontSize;
        settings.InterfaceFont = Known(InterfaceFont, installedFonts);
        settings.Corners = Limit(Corners, 0, LookResources.MaxCorners, defaults.Corners);
        settings.Density = Known(Density, LookResources.Densities.Select(density => density.Name)) ?? defaults.Density;
        settings.GlassButtons = GlassButtons ?? defaults.GlassButtons;
        settings.ButtonOpacity = Limit(ButtonOpacity, 0, 100, defaults.ButtonOpacity);
        settings.CursorStyle = Known(CursorStyle, CursorShapes.Drawn) ?? defaults.CursorStyle;
        settings.CursorSize = Limit(CursorSize, CursorShapes.MinSize, CursorShapes.MaxSize, defaults.CursorSize);
        settings.CursorColor = Color(CursorColor);
        settings.ClickRipple = ClickRipple ?? defaults.ClickRipple;
        settings.HoverEffect = Known(HoverEffect, HoverMotion.Effects) ?? defaults.HoverEffect;
        settings.PressEffect = PressEffect ?? defaults.PressEffect;
        settings.TabFade = TabFade ?? defaults.TabFade;
        settings.MotionSpeed = Limit(MotionSpeed, HoverMotion.MinSpeed, HoverMotion.MaxSpeed, defaults.MotionSpeed);
        settings.BackgroundTheme = Known(BackgroundTheme, PremadeThemes.All.Select(theme => theme.Name)) ?? defaults.BackgroundTheme;
        settings.WallpaperBlur = WallpaperBlur ?? defaults.WallpaperBlur;
        settings.WallpaperIntensity = Limit(WallpaperIntensity, AppSettings.MinWallpaperIntensity, 100, defaults.WallpaperIntensity);
        settings.WallpaperDim = Limit(WallpaperDim, 0, 90, defaults.WallpaperDim);
        settings.PanelOpacity = PanelOpacity is { } panel ? Math.Clamp(panel, 0, 100) : null;
        settings.VideoSpeed = Limit(VideoSpeed, 25, 200, defaults.VideoSpeed);
        settings.StarColor = Color(StarColor);
    }

    private static string? Known(string? value, IEnumerable<string> allowed) => allowed.FirstOrDefault(name => string.Equals(name, value, StringComparison.Ordinal));

    private static string? Color(string? hex) => PremadeThemes.ParseColor(hex) is null ? null : hex;

    private static int Limit(int? value, int low, int high, int fallback) => value is { } number ? Math.Clamp(number, low, high) : fallback;
}
