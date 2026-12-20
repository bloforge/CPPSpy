using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

internal static class ExtensionMethods
{
    public static bool HasAttribute(IReadOnlyList<string> attributes) => attributes.Any(IsExtensionAttribute);

    public static bool IsExtensionAttribute(string attributeLine)
    {
        string name = AttributeNoise.AttributeName(attributeLine);
        int dot = name.LastIndexOf('.');
        if (dot >= 0) name = name[(dot + 1)..];
        return name is "Extension" or "ExtensionAttribute";
    }
}
