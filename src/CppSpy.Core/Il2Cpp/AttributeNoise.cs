namespace CppSpy.Core.Il2Cpp;

internal static class AttributeNoise
{
    private static readonly HashSet<string> AlwaysHidden = new(StringComparer.Ordinal) { "RequiredByNativeCode", "ReflectedPropertyBag" };

    private static readonly HashSet<string> FieldOnly = new(StringComparer.Ordinal) { "SerializeField", "Tooltip", "Header", "Space" };

    private static readonly HashSet<string> Inspector = new(StringComparer.Ordinal)
    {
        "SerializeField", "Tooltip", "Header", "Space", "Range", "HideInInspector", "TextArea", "Multiline", "Min", "ColorUsage", "GradientUsage", "Delayed", "Interface",
    };

    public static bool IsHidden(string attributeLine, AttributeTarget target)
    {
        string name = AttributeName(attributeLine);
        int dot = name.LastIndexOf('.');
        if (dot >= 0) name = name[(dot + 1)..];
        if (AlwaysHidden.Contains(name)) return true;
        return name switch
        {
            "CompilerGenerated" => target.InGeneratedType || !target.Name.Contains('<', StringComparison.Ordinal),
            "CreateAssetMenu" => target.IsType && !target.IsScriptableObject,
            "DefaultMember" => target.IsType && target.HasIndexer,
            "Extension" => (target.IsMethod && (!target.IsStatic || !target.InStaticClass)) || (target.IsType && !target.InStaticClass),
            "SerializeField" when target.IsField && target.IsPublic => true,
            _ when FieldOnly.Contains(name) && !target.IsField => true,
            _ when Inspector.Contains(name) => target.InGeneratedType || (target.IsField && target.IsStatic),
            _ => false,
        };
    }

    internal static string AttributeName(string attributeLine)
    {
        int start = attributeLine.StartsWith('[') ? 1 : 0;
        int end = attributeLine.IndexOfAny(['(', ']'], start);
        return end < 0 ? attributeLine[start..] : attributeLine[start..end];
    }
}
