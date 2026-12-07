using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Assets;

public static class ScriptLinks
{
    private const string DllSuffix = ".dll";

    public static MonoScriptInfo ScriptOf(string className, string namespaceName, string imageName) =>
        new(TypeTable.StripArity(className), namespaceName, AssemblyName(imageName));

    public static bool SameScript(MonoScriptInfo left, MonoScriptInfo right) =>
        string.Equals(left.ClassName, right.ClassName, StringComparison.Ordinal) &&
        string.Equals(left.Namespace, right.Namespace, StringComparison.Ordinal) &&
        string.Equals(AssemblyName(left.AssemblyName), AssemblyName(right.AssemblyName), StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<AssetRow> RowsOf(IReadOnlyList<AssetRow> rows, MonoScriptInfo script) =>
        rows.Where(row => ScriptOfRow(row) is { } rowScript && SameScript(rowScript, script)).ToList();

    public static MonoScriptInfo? ScriptOfRow(AssetRow row) =>
        row.TypeName == "MonoScript" ? row.Serialized.MonoScript(row.Object) : row.Script;

    private static string AssemblyName(string name) =>
        name.EndsWith(DllSuffix, StringComparison.OrdinalIgnoreCase) ? name[..^DllSuffix.Length] : name;
}
