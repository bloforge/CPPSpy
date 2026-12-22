using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace CppSpy.App.Services;

public static class LookResources
{
    public const int MaxCorners = 12;
    private const string DefaultCodeFonts = "Cascadia Mono, Consolas, Courier New";
    private const string FluentFontKey = "ContentControlThemeFontFamily";

    public static readonly IReadOnlyList<(string Name, double RowHeight)> Densities = new[] { ("Compact", 19.0), ("Normal", 22.0), ("Roomy", 28.0) };

    public static void Initialize() =>
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.SizeChangedEvent, new SizeChangedEventHandler((sender, _) => ApplyFont((Window)sender)));

    public static void Apply()
    {
        var settings = AppSettings.Shared;
        var resources = Application.Current.Resources;
        int corners = Math.Clamp(settings.Corners, 0, MaxCorners);
        resources["ControlCornerRadius"] = new CornerRadius(corners);
        resources["InnerCornerRadius"] = new CornerRadius(Math.Max(0, corners - 1));
        resources["OverlayCornerRadius"] = resources["PopupCornerRadius"] = new CornerRadius(corners == 0 ? 0 : corners + 1);
        resources["TreeRowHeight"] = Densities.FirstOrDefault(density => density.Name == settings.Density, Densities[1]).RowHeight;
        resources["MonoFont"] = new FontFamily(settings.CodeFont is { Length: > 0 } font ? $"{font}, {DefaultCodeFonts}" : DefaultCodeFonts);
        if (settings.InterfaceFont is { Length: > 0 } text) resources[FluentFontKey] = new FontFamily(text);
        else resources.Remove(FluentFontKey);
        foreach (Window window in Application.Current.Windows) ApplyFont(window);
    }

    private static void ApplyFont(Window window)
    {
        if (AppSettings.Shared.InterfaceFont is not { Length: > 0 } font) window.ClearValue(Control.FontFamilyProperty);
        else if (window.FontFamily.Source != font) window.FontFamily = new FontFamily(font);
    }
}
