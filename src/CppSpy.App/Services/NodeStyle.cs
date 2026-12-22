using System.Windows.Media;
using CppSpy.Core.Explorer;

namespace CppSpy.App.Services;

public static class NodeStyle
{
    public readonly record struct Badge(string Letter, Brush Fill);

    private static Brush Solid(byte red, byte green, byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }

    private static readonly Brush Blue = Solid(0x3B, 0x82, 0xD6), DarkBlue = Solid(0x2F, 0x62, 0xA8), Green = Solid(0x2E, 0x9E, 0x6B),
        Purple = Solid(0x9A, 0x6B, 0xD1), Orange = Solid(0xD9, 0x8E, 0x2B), Teal = Solid(0x1F, 0xA6, 0xB3), Pink = Solid(0xC8, 0x5A, 0x94),
        Sky = Solid(0x4F, 0x9F, 0xD0), Lime = Solid(0x5E, 0xA8, 0x45), Gray = Solid(0x77, 0x7F, 0x8C), Red = Solid(0xC9, 0x5B, 0x4F), Gold = Solid(0xC9, 0xA2, 0x22);

    private static readonly Badge None = new("", Brushes.Transparent);

    public static Badge For(NodeKind kind) => kind switch
    {
        NodeKind.Group => None,
        NodeKind.Page => new("…", Gray),
        NodeKind.Assembly => new("A", Purple),
        NodeKind.Namespace => new("{}", Gray),
        NodeKind.Class => new("#", Blue),
        NodeKind.StaticClass => new("#", DarkBlue),
        NodeKind.Struct => new("S", Green),
        NodeKind.Interface => new("I", Purple),
        NodeKind.Enum => new("E", Orange),
        NodeKind.Delegate => new("D", Teal),
        NodeKind.Script => new("#", Blue),
        NodeKind.Method => new("ƒ", Pink),
        NodeKind.Constructor => new("+", Pink),
        NodeKind.GenericMethod => new("ƒ", Purple),
        NodeKind.Field => new("F", Sky),
        NodeKind.Property => new("P", Lime),
        NodeKind.Event => new("V", Gold),
        NodeKind.Function => new("ƒ", Blue),
        NodeKind.PltStub => new("→", Gray),
        NodeKind.String => new("\"", Teal),
        NodeKind.Literal => new("\"", Green),
        NodeKind.Section => new("§", Gray),
        NodeKind.Segment => new("▭", Gray),
        NodeKind.Import => new("↓", Orange),
        NodeKind.Export => new("↑", Green),
        NodeKind.Library => new("L", Gray),
        NodeKind.Jni => new("J", Red),
        NodeKind.Bookmark => new("★", Gold),
        NodeKind.Patch => new("✎", Orange),
        NodeKind.Secret => new("!", Red),
        NodeKind.Hook => new("H", Purple),
        NodeKind.PackageFile => new("▤", Gray),
        _ => None,
    };
}
