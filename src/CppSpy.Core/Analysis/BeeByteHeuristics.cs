using System.Text.RegularExpressions;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Analysis;

public static class BeeByteHeuristics
{
    private static readonly Regex Garbled = new(@"^[A-Z]{6,}$", RegexOptions.Compiled);

    public static bool LooksGarbled(string name) => Garbled.IsMatch(name);

    public static bool LooksObfuscated(Il2CppProgram program)
    {
        if (program.Images.Any(im => im.Name.Contains("beebyte", StringComparison.OrdinalIgnoreCase))) return true;
        for (int typeIndex = 0; typeIndex < program.Types.Length; typeIndex++)
            if (program.Types[typeIndex].Namespace.Contains("beebyte", StringComparison.OrdinalIgnoreCase)) return true;

        int sampled = 0, garbled = 0;
        foreach (var field in program.Meta.Fields)
        {
            if (sampled >= 2000) break;
            sampled++;
            if (LooksGarbled(program.Meta.GetString(field.NameIndex))) garbled++;
        }
        return sampled >= 8 && garbled * 100 / sampled >= 15;
    }
}
