using System.Windows.Media;

namespace CppSpy.App.Services;

public sealed record PremadeTheme(string Name, string Media, string Stars)
{
    public string Source => "pack://application:,,,/Backgrounds/" + Media;

    public Color StarColor => (Color)ColorConverter.ConvertFromString(Stars);
}

public static class PremadeThemes
{
    public const string Default = "Lake at Night";

    public static readonly IReadOnlyList<PremadeTheme> All = new List<PremadeTheme>
    {
        new("Sunset", "sunset.jpg", "#FFE3B8"),
        new("Sunset Video", "sunset-video.mp4", "#FFE3B8"),
        new("Dusk Skyline", "city-skyline.jpg", "#FFF2C4"),
        new("Mountains", "mountains.jpg", "#E8F4FF"),
        new("Northern Lights", "northern-lights.jpg", "#B8FFD9"),
        new("Ocean", "ocean.jpg", "#D8F4FF"),
        new("Desert Forest", "forest.jpg", "#FFEFD0"),
        new("Deep Space", "deep-space.jpg", "#FFFFFF"),
        new("Lake at Night", "lake-night.jpg", "#FFFFFF"),
        new("Desert Dunes", "desert.jpg", "#FFE9C7"),
        new("Snowy Peaks", "snow.jpg", "#FFFFFF"),
        new("Neon City", "neon-rain.jpg", "#FFB3E6"),
    };

    public static readonly string[] Welcome = { "Sunset Video", "Mountains", "Ocean", "Desert Forest", "Snowy Peaks", "Neon City" };

    public static PremadeTheme Find(string? name) => All.FirstOrDefault(t => t.Name == name) ?? All.First(t => t.Name == Default);
}
