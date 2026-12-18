namespace CppSpy.Core.Il2Cpp;

internal static class AttributeNoise
{
    private static readonly HashSet<string> AlwaysHidden = new(StringComparer.Ordinal) { "RequiredByNativeCode", "ReflectedPropertyBag" };

    public static bool IsHidden(string attributeLine, string memberName)
    {
        string name = AttributeName(attributeLine);
        if (AlwaysHidden.Contains(name)) return true;
        return name == "CompilerGenerated" && !memberName.Contains('<', StringComparison.Ordinal);
    }

    internal static string AttributeName(string attributeLine)
    {
        int start = attributeLine.StartsWith('[') ? 1 : 0;
        int end = attributeLine.IndexOfAny(['(', ']'], start);
        return end < 0 ? attributeLine[start..] : attributeLine[start..end];
    }
}
