using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Patching;

internal static class ScriptNewClass
{
    public const string ImageName = "CppSpy.Scripts.dll";
    public const string KeyPrefix = "class:";

    public static Result<string> KeyOf(string source)
    {
        var tree = SyntaxTree.Parse(source);
        if (tree.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)) return Result<string>.Fail("the source does not parse");
        var root = tree.Root;
        if (root.Namespaces.Count > 1 || root.Namespaces.Any(space => space.Namespaces.Count > 0)) return Result<string>.Fail("a new script must use one namespace");
        string ns = root.Namespaces.Count == 1 ? root.Namespaces[0].Name : "";
        var types = root.Types.Concat(root.Namespaces.SelectMany(space => space.Types)).ToList();
        if (types.Count != 1 || types[0] is not ClassDeclaration declaration) return Result<string>.Fail("a new script must declare exactly one class");
        if (declaration.Kind != ClassKind.Class) return Result<string>.Fail("a new script must be a class");
        return Result<string>.Ok(KeyPrefix + (ns.Length > 0 ? ns + "." : "") + declaration.Name);
    }
}
