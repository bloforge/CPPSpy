using System.Windows;
using System.Windows.Media;

namespace CppSpy.App.Services;

public static class ThemeBus
{
    public static bool IsDark { get; private set; }
    public static event Action? Changed;

    public static void Update()
    {
        var brush = Application.Current.Resources[ThemePalette.TextKey] as SolidColorBrush;
        var color = brush?.Color ?? Colors.Black;
        IsDark = (color.R + color.G + color.B) / 3 > 128;
        Changed?.Invoke();
    }
}
