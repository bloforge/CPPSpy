namespace CppSpy.Core.Decompiler;

internal static class BackingFields
{
    private const string Suffix = ">k__BackingField";

    public static string? PropertyName(string fieldName) =>
        fieldName.Length > Suffix.Length + 1 && fieldName[0] == '<' && fieldName.EndsWith(Suffix, StringComparison.Ordinal)
            ? fieldName[1..^Suffix.Length]
            : null;
}
