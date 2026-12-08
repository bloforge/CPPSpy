using System.Windows;
using System.Windows.Media;
using ICSharpCode.AvalonEdit.Highlighting;

namespace CppSpy.App.Services;

public static class CodeColorSchemes
{
    public const string DefaultName = "Default";

    public sealed record Scheme(
        string Name,
        bool Dark,
        Color Text,
        Color LineNumber,
        Color CurrentLine,
        Color Selection,
        Color Comment,
        Color Str,
        Color Number,
        Color Keyword,
        Color Method,
        Color Preprocessor,
        Color Punctuation,
        Color Call,
        Color Branch,
        Color Return,
        Color Patched,
        Color Bookmark,
        Color AsmComment);

    private static readonly string[] KeywordNames =
    {
        "ValueTypeKeywords", "ReferenceTypeKeywords", "Keywords", "GotoKeywords", "ContextKeywords", "ExceptionKeywords", "CheckedKeyword",
        "UnsafeKeywords", "OperatorKeywords", "ParameterModifiers", "Modifiers", "Visibility", "NamespaceKeywords", "GetSetAddRemove",
        "TrueFalse", "TypeKeywords", "ThisOrBaseReference", "NullOrValueKeywords",
    };

    public static readonly IReadOnlyList<Scheme> All = new List<Scheme>
    {
        new(DefaultName, true, Hex("DCDCDC"), Hex("858585"), Hex("22FFFFFF"), Hex("70264F78"), Hex("6A9955"), Hex("CE9178"), Hex("B5CEA8"),
            Hex("569CD6"), Hex("DCDCAA"), Hex("9B9B9B"), Hex("DCDCDC"), Hex("3B8FE8"), Hex("B070D0"), Hex("E0605A"), Hex("E69F00"), Hex("E6B800"), Hex("5FA85F")),
        new("Ember", true, Hex("F2E6D9"), Hex("7D6E5F"), Hex("22FFFFFF"), Hex("706B4A2E"), Hex("9A8A78"), Hex("E8A87C"), Hex("F6C177"),
            Hex("E07A5F"), Hex("FFD166"), Hex("B8A99A"), Hex("D9CCBD"), Hex("7FB3FF"), Hex("E38BD6"), Hex("FF6B6B"), Hex("FFB347"), Hex("FFD166"), Hex("9AB58C")),
        new("Moss", true, Hex("D8E4D0"), Hex("6B7F68"), Hex("2200C853"), Hex("704E8D5A"), Hex("7FA37A"), Hex("D9B99B"), Hex("A8D5BA"),
            Hex("9BD17D"), Hex("E8E0A0"), Hex("A3A3A3"), Hex("C9D3C3"), Hex("6FB6E0"), Hex("C792EA"), Hex("F28B82"), Hex("FFCB6B"), Hex("F9E079"), Hex("7FA37A")),
        new("Default", false, Hex("1E1E1E"), Hex("237893"), Hex("18000000"), Hex("70ADD6FF"), Hex("008000"), Hex("A31515"), Hex("098658"),
            Hex("0000FF"), Hex("74531F"), Hex("808080"), Hex("1E1E1E"), Hex("1F5FBF"), Hex("7A3E9D"), Hex("B3261E"), Hex("B36B00"), Hex("9A7400"), Hex("2E7D32")),
        new("Harbor", false, Hex("1F2A36"), Hex("4D6A85"), Hex("180B3D5C"), Hex("70A9C7E6"), Hex("5B6B7A"), Hex("9C4221"), Hex("1B6B5A"),
            Hex("1F4E9C"), Hex("6B3FA0"), Hex("6B7785"), Hex("1F2A36"), Hex("1F4E9C"), Hex("6B3FA0"), Hex("A11D1D"), Hex("9A5B00"), Hex("8A6D00"), Hex("2F6B3A")),
        new("Paper", false, Hex("2B2118"), Hex("7A6A56"), Hex("18A07F3A"), Hex("70E8C98A"), Hex("6E6255"), Hex("8B3A1A"), Hex("3B6E2F"),
            Hex("6A1B9A"), Hex("7A5C12"), Hex("6C6C6C"), Hex("2B2118"), Hex("1B4F8A"), Hex("6A1B9A"), Hex("A02323"), Hex("8A5300"), Hex("8C6A00"), Hex("2F6B3A")),
    };

    public static string Selected { get; set; } = DefaultName;

    public static Scheme For(bool dark) =>
        All.FirstOrDefault(scheme => scheme.Name == Selected && scheme.Dark == dark)
        ?? All.First(scheme => scheme.Name == DefaultName && scheme.Dark == dark);

    public static IReadOnlyList<string> Names => All.Select(scheme => scheme.Name).Distinct().ToList();

    public static void ApplyBrushes(bool dark)
    {
        var scheme = For(dark);
        var resources = Application.Current.Resources;
        resources["CodeCallBrush"] = Frozen(scheme.Call);
        resources["CodeBranchBrush"] = Frozen(scheme.Branch);
        resources["CodeReturnBrush"] = Frozen(scheme.Return);
        resources["CodePatchedBrush"] = Frozen(scheme.Patched);
        resources["CodeBookmarkBrush"] = Frozen(scheme.Bookmark);
        resources["CodeAsmCommentBrush"] = Frozen(scheme.AsmComment);
    }

    public static void Colorize(IHighlightingDefinition definition, Scheme scheme)
    {
        Recolor(definition, "Comment", scheme.Comment);
        Recolor(definition, "String", scheme.Str);
        Recolor(definition, "Char", scheme.Str);
        Recolor(definition, "Preprocessor", scheme.Preprocessor);
        Recolor(definition, "Punctuation", scheme.Punctuation);
        Recolor(definition, "NumberLiteral", scheme.Number);
        foreach (var name in KeywordNames) Recolor(definition, name, scheme.Keyword);
        Recolor(definition, "MethodCall", scheme.Method);
    }

    private static void Recolor(IHighlightingDefinition definition, string name, Color color)
    {
        if (definition.GetNamedColor(name) is { } named) named.Foreground = new SimpleHighlightingBrush(color);
    }

    private static Color Hex(string rgb)
    {
        int value = Convert.ToInt32(rgb, 16);
        if (rgb.Length == 6) return Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
