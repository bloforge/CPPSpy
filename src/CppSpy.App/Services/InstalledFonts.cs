using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace CppSpy.App.Services;

public static class InstalledFonts
{
    private const double Tolerance = 0.001;

    public static (IReadOnlyList<string> All, IReadOnlyList<string> Code) Read()
    {
        var all = new List<string>();
        var code = new List<string>();
        foreach (var family in Fonts.SystemFontFamilies)
        {
            if (!new Typeface(family, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal).TryGetGlyphTypeface(out var glyphs)) continue;
            if (Width(glyphs, 'i') is not { } narrow || Width(glyphs, 'W') is not { } wide) continue;
            all.Add(family.Source);
            if (Math.Abs(narrow - wide) < Tolerance) code.Add(family.Source);
        }
        all.Sort(StringComparer.Create(CultureInfo.InvariantCulture, ignoreCase: true));
        code.Sort(StringComparer.Create(CultureInfo.InvariantCulture, ignoreCase: true));
        return (all, code);
    }

    private static double? Width(GlyphTypeface glyphs, char character) =>
        glyphs.CharacterToGlyphMap.TryGetValue(character, out ushort glyph) ? glyphs.AdvanceWidths[glyph] : null;
}
