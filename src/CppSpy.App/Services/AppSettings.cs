using System.IO;
using System.Text.Json;

namespace CppSpy.App.Services;

public sealed class AppSettings
{
    public const int MinWallpaperIntensity = 10;

    private const int MaxRecent = 12;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public List<string> Recent { get; set; } = new();
    public string Theme { get; set; } = "Dark";
    public double SidebarWidth { get; set; } = 360;
    public double XRefWidth { get; set; } = 340;
    public bool ShowXRefs { get; set; } = true;
    public double CodeFontSize { get; set; } = 13;
    public double WindowWidth { get; set; } = 1500;
    public double WindowHeight { get; set; } = 900;
    public bool WindowMaximized { get; set; }
    public string? LastFolder { get; set; }
    public string BackgroundTheme { get; set; } = PremadeThemes.Default;
    public string? Wallpaper { get; set; }
    public bool WallpaperBlur { get; set; } = true;
    public int WallpaperIntensity { get; set; } = 100;
    public int WallpaperDim { get; set; }
    public int? PanelOpacity { get; set; }
    public string? StarColor { get; set; }
    public string? Accent { get; set; }
    public string CodeScheme { get; set; } = "Default";
    public string? CodeFont { get; set; }
    public string? InterfaceFont { get; set; }
    public int Corners { get; set; } = 2;
    public string Density { get; set; } = "Normal";
    public bool GlassButtons { get; set; } = true;
    public int ButtonOpacity { get; set; } = 30;
    public string CursorStyle { get; set; } = CursorShapes.Windows;
    public string? CursorFile { get; set; }
    public int CursorSize { get; set; } = 32;
    public string? CursorColor { get; set; }
    public bool ClickRipple { get; set; }
    public string HoverEffect { get; set; } = HoverMotion.Fade;
    public bool PressEffect { get; set; } = true;
    public bool TabFade { get; set; } = true;
    public int MotionSpeed { get; set; } = 140;
    public int VideoSpeed { get; set; } = 100;
    public bool FirstRunDone { get; set; }
    public int Rating { get; set; }
    public bool CheckForAnnouncements { get; set; } = true;
    public string? AnnouncementHash { get; set; }
    public bool CheckForUpdates { get; set; } = true;
    public string? DismissedUpdate { get; set; }
    public string? OpenedPath { get; set; }
    public bool ExitedCleanly { get; set; } = true;
    public bool SoundAutoPlay { get; set; }
    public bool SoundLoop { get; set; }
    public double SoundVolume { get; set; } = 1;

    private static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CPPSpy");
    public static string FilePath => Path.Combine(Folder, "settings.json");

    private static AppSettings? _shared;

    public static AppSettings Shared => _shared ??= Load();

    public static AppSettings Load()
    {
        if (!File.Exists(FilePath)) return new AppSettings();
        try
        {
            var settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
            if (settings.WallpaperIntensity < MinWallpaperIntensity) settings.WallpaperIntensity = 100;
            settings.WallpaperDim = Math.Clamp(settings.WallpaperDim, 0, 90);
            if (settings.PanelOpacity is { } panel) settings.PanelOpacity = Math.Clamp(panel, 0, 100);
            return settings;
        }
        catch (Exception exception) when (exception is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    public void AddRecent(string path)
    {
        Recent.RemoveAll(item => string.Equals(item, path, StringComparison.OrdinalIgnoreCase));
        Recent.Insert(0, path);
        if (Recent.Count > MaxRecent) Recent.RemoveRange(MaxRecent, Recent.Count - MaxRecent);
        LastFolder = Path.GetDirectoryName(path);
    }
}
