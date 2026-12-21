using CppSpy.Core.Scripting.Metadata;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Scripting.Patching;

internal static class ScriptNewClass
{
    public const string ImageName = "CppSpy.Scripts.dll";
    public const string KeyPrefix = "class:";
    private const uint ObjectInstanceSize = 16;

    public static Result<NewScriptClass> Describe(string source, int objectType)
    {
        var tree = SyntaxTree.Parse(source);
        if (tree.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error)) return Result<NewScriptClass>.Fail("the source does not parse");
        var root = tree.Root;
        if (root.Namespaces.Count > 1 || root.Namespaces.Any(space => space.Namespaces.Count > 0)) return Result<NewScriptClass>.Fail("a new script must use one namespace");
        string ns = root.Namespaces.Count == 1 ? root.Namespaces[0].Name : "";
        var types = root.Types.Concat(root.Namespaces.SelectMany(space => space.Types)).ToList();
        if (types.Count != 1 || types[0] is not ClassDeclaration declaration) return Result<NewScriptClass>.Fail("a new script must declare exactly one class");
        if (declaration.Kind != ClassKind.Class) return Result<NewScriptClass>.Fail("a new script must be a class");
        if (declaration.BaseTypes.Count > 0) return Result<NewScriptClass>.Fail("a new script class must derive from object for now");
        if (declaration.Members.Any(member => member is FieldDeclaration)) return Result<NewScriptClass>.Fail("fields in new script classes are not supported yet");
        if (declaration.Members.Any(member => member is ClassDeclaration)) return Result<NewScriptClass>.Fail("nested classes are not supported in new scripts");
        return Result<NewScriptClass>.Ok(new NewScriptClass(ImageName, ns, declaration.Name, objectType, ObjectInstanceSize, [], []));
    }

    public static string Key(NewScriptClass script) => KeyPrefix + (script.Namespace.Length > 0 ? script.Namespace + "." : "") + script.Name;
}
