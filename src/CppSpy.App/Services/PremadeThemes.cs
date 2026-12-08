using System.Windows.Media;

namespace CppSpy.App.Services;

public sealed record PremadeTheme(string Name, string Media, string Stars, string Group)
{
    public string Source => "pack://application:,,,/Backgrounds/" + Media;

    public string ThumbSource => "pack://application:,,,/Backgrounds/" + (Media.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase) ? "sunset.jpg" : Media);

    public Color StarColor => (Color)ColorConverter.ConvertFromString(Stars);
}

public static class PremadeThemes
{
    public const string Default = "Lake at Night";

    public static readonly IReadOnlyList<PremadeTheme> All = new List<PremadeTheme>
    {
        new("Sunset", "sunset.jpg", "#FFE3B8", "Sky"),
        new("Sunset Video", "sunset-video.mp4", "#FFE3B8", "Sky"),
        new("Dusk Skyline", "city-skyline.jpg", "#FFF2C4", "City"),
        new("Mountains", "mountains.jpg", "#E8F4FF", "Landscape"),
        new("Northern Lights", "northern-lights.jpg", "#B8FFD9", "Sky"),
        new("Ocean", "ocean.jpg", "#D8F4FF", "Landscape"),
        new("Desert Forest", "forest.jpg", "#FFEFD0", "Landscape"),
        new("Deep Space", "deep-space.jpg", "#FFFFFF", "Sky"),
        new("Lake at Night", "lake-night.jpg", "#FFFFFF", "Sky"),
        new("Desert Dunes", "desert.jpg", "#FFE9C7", "Landscape"),
        new("Snowy Peaks", "snow.jpg", "#FFFFFF", "Landscape"),
        new("Neon City", "neon-rain.jpg", "#FFB3E6", "City"),
    };

    public static readonly string[] Welcome = { "Sunset Video", "Mountains", "Ocean", "Desert Forest", "Snowy Peaks", "Neon City" };

    public static readonly IReadOnlyList<(string Name, string Hex)> StarColors = new List<(string, string)>
    {
        ("Match Background", ""),
        ("Gold", "#FFE3B8"),
        ("Ice", "#D8F4FF"),
        ("Mint", "#B8FFD9"),
        ("Rose", "#FFB3E6"),
        ("White", "#FFFFFF"),
    };

    public static PremadeTheme Find(string? name) => All.FirstOrDefault(t => t.Name == name) ?? All.First(t => t.Name == Default);

    public static Color? ParseStarColor(string? hex)
    {
        if (string.IsNullOrEmpty(hex)) return null;
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
