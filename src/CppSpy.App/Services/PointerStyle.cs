using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace CppSpy.App.Services;

public static class PointerStyle
{
    private static Cursor? _arrow;
    private static Cursor? _link;
    private static string _applied = "";

    public static void Initialize()
    {
        EventManager.RegisterClassHandler(typeof(FrameworkElement), Mouse.QueryCursorEvent, new QueryCursorEventHandler(OnQueryCursor), handledEventsToo: true);
        ThemeBus.Changed += () => Apply();
    }

    public static Color ColorNow =>
        PremadeThemes.ParseColor(AppSettings.Shared.CursorColor) ?? (Application.Current.TryFindResource(ThemePalette.AccentKey) as SolidColorBrush)?.Color ?? ThemePalette.DefaultAccent;

    public static string? Apply()
    {
        var settings = AppSettings.Shared;
        var color = ColorNow;
        string wanted = $"{settings.CursorStyle}|{settings.CursorFile}|{settings.CursorSize}|{color}";
        if (wanted == _applied) return null;
        _applied = wanted;
        (_arrow, _link) = (null, null);
        if (settings.CursorStyle == CursorShapes.File && settings.CursorFile is { } path)
        {
            var opened = CursorShapes.Open(path, settings.CursorSize);
            _arrow = _link = opened.Value;
            Mouse.UpdateCursor();
            return opened.Error;
        }
        if (CursorShapes.Drawn.Contains(settings.CursorStyle))
        {
            _arrow = CursorShapes.Make(settings.CursorStyle, settings.CursorSize, color, link: false).Value;
            _link = CursorShapes.Make(settings.CursorStyle, settings.CursorSize, color, link: true).Value;
        }
        Mouse.UpdateCursor();
        return null;
    }

    private static void OnQueryCursor(object sender, QueryCursorEventArgs e)
    {
        if (_arrow is null || VisualTreeHelper.GetParent((DependencyObject)sender) is not null) return;
        if (!e.Handled || e.Cursor == Cursors.Arrow)
        {
            e.Cursor = _arrow;
            e.Handled = true;
        }
        else if (e.Cursor == Cursors.Hand) e.Cursor = _link;
    }
}
