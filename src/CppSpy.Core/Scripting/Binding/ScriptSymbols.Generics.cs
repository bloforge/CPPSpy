using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class ScriptSymbols
{
    private static readonly HashSet<string> TypeOverloadNames = new(StringComparer.Ordinal)
    {
        "GetComponent", "GetComponentInChildren", "GetComponentInParent", "AddComponent", "FindObjectOfType", "CreateInstance", "Load",
    };

    public bool HasTypeOverload(string name) => TypeOverloadNames.Contains(name);

    public bool IsUnityMethod(MethodSymbol method) =>
        method.DeclaringType >= 0 && method.DeclaringType < Program.Types.Length && Program.Types[method.DeclaringType].Namespace.StartsWith("UnityEngine", StringComparison.Ordinal);

    public TypeRef Substitute(TypeRef type, IReadOnlyList<TypeRef> classArgs, IReadOnlyList<TypeRef> methodArgs)
    {
        switch (type.Code)
        {
            case Et.Var when GenericPosition(type.GenericParam) is var p && p < classArgs.Count:
                return classArgs[p];
            case Et.MVar when GenericPosition(type.GenericParam) is var p && p < methodArgs.Count:
                return methodArgs[p];
            case Et.SzArray or Et.Array or Et.Ptr when type.Element is { } element:
                return new TypeRef
                {
                    Code = type.Code,
                    ByRef = type.ByRef,
                    Pinned = type.Pinned,
                    Element = Substitute(element, classArgs, methodArgs),
                    Rank = type.Rank,
                };
            case Et.GenericInst:
                return new TypeRef
                {
                    Code = type.Code,
                    ByRef = type.ByRef,
                    Pinned = type.Pinned,
                    TypeDef = type.TypeDef,
                    Args = type.Args.Select(arg => Substitute(arg, classArgs, methodArgs)).ToArray(),
                    GenericDefIsValueType = type.GenericDefIsValueType,
                };
            default:
                return type;
        }
    }

    private int GenericPosition(int genericParam) =>
        genericParam >= 0 && genericParam < Program.Meta.GenericParams.Length ? Program.Meta.GenericParams[genericParam].Num : -1;

    public static string KeyOf(TypeRef type)
    {
        string text = type.Code switch
        {
            Et.GenericInst => "#" + type.TypeDef + "<" + string.Join(",", type.Args.Select(KeyOf)) + ">",
            Et.Class or Et.ValueType => "#" + type.TypeDef,
            Et.SzArray => KeyOf(type.Element!) + "[]",
            Et.Array => KeyOf(type.Element!) + "[" + type.Rank + "]",
            Et.Ptr => KeyOf(type.Element!) + "*",
            Et.Var => "!" + type.GenericParam,
            Et.MVar => "!!" + type.GenericParam,
            _ => "@" + type.Code,
        };
        return type.ByRef ? text + "&" : text;
    }

    public TypeRef? GenericInstance(int typeDef, IReadOnlyList<TypeRef> args)
    {
        var key = KeyOf(new TypeRef { Code = Et.GenericInst, TypeDef = typeDef, Args = args.ToArray() });
        lock (_gate)
        {
            _instances ??= IndexInstances();
            return _instances.GetValueOrDefault(key);
        }
    }

    private Dictionary<string, TypeRef> IndexInstances()
    {
        var index = new Dictionary<string, TypeRef>(StringComparer.Ordinal);
        var table = Program.TypeTable;
        for (int i = 0; i < table.Count; i++)
        {
            var type = table.Get(i);
            if (type.Code == Et.GenericInst) index.TryAdd(KeyOf(type), type);
        }
        return index;
    }

    public GenericMethodInfo? FindGenericMethod(int methodIndex, IReadOnlyList<TypeRef> classArgs, IReadOnlyList<TypeRef> methodArgs)
    {
        var key = GenericMethodKey(methodIndex, classArgs, methodArgs);
        lock (_gate)
        {
            _genericMethods ??= IndexGenericMethods();
            return _genericMethods.GetValueOrDefault(key);
        }
    }

    private Dictionary<string, GenericMethodInfo> IndexGenericMethods()
    {
        var index = new Dictionary<string, GenericMethodInfo>(StringComparer.Ordinal);
        foreach (var generic in Program.GenericMethods)
            index.TryAdd(GenericMethodKey(generic.MethodDefIndex, generic.ClassArgs, generic.MethodArgs), generic);
        return index;
    }

    private static string GenericMethodKey(int methodIndex, IReadOnlyList<TypeRef> classArgs, IReadOnlyList<TypeRef> methodArgs) =>
        methodIndex + "|" + string.Join(",", classArgs.Select(KeyOf)) + "|" + string.Join(",", methodArgs.Select(KeyOf));
}
