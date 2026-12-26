using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Binding;

public sealed partial class ScriptSymbols
{
    public TypeRef? BaseOf(TypeRef type)
    {
        if (type.TypeDef < 0 || type.TypeDef >= Program.Meta.Types.Length) return null;
        int parent = Program.Meta.Types[type.TypeDef].ParentIndex;
        if (parent < 0 || TypeAt(parent) is not { } baseType) return null;
        return Substitute(baseType, type.Args, Array.Empty<TypeRef>());
    }

    public IReadOnlyList<TypeRef> InterfacesOf(TypeRef type)
    {
        var result = new List<TypeRef>();
        if (type.TypeDef < 0 || type.TypeDef >= Program.Meta.Types.Length) return result;
        var definition = Program.Meta.Types[type.TypeDef];
        for (int k = 0; k < definition.InterfacesCount; k++)
        {
            int index = definition.InterfacesStart + k;
            if (index < 0 || index >= Program.Meta.Interfaces.Length) break;
            if (TypeAt(Program.Meta.Interfaces[index]) is { } iface)
                result.Add(Substitute(iface, type.Args, Array.Empty<TypeRef>()));
        }
        return result;
    }

    public List<TypeRef> Hierarchy(TypeRef type)
    {
        var chain = new List<TypeRef>();
        for (TypeRef? current = type; current is not null && chain.Count < 32; current = BaseOf(current)) chain.Add(current);
        var result = new List<TypeRef>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<TypeRef>();
        foreach (var owner in chain)
        {
            if (seen.Add(KeyOf(owner))) result.Add(owner);
            foreach (var iface in InterfacesOf(owner)) pending.Enqueue(iface);
        }
        while (pending.Count > 0)
        {
            var iface = pending.Dequeue();
            if (!seen.Add(KeyOf(iface))) continue;
            result.Add(iface);
            foreach (var inherited in InterfacesOf(iface)) pending.Enqueue(inherited);
        }
        return result;
    }

    public bool IsInterface(int typeDef) => typeDef >= 0 && typeDef < Program.Types.Length && Program.Types[typeDef].IsInterface;

    public bool IsValueType(int typeDef) => typeDef >= 0 && typeDef < Program.Types.Length && Program.Types[typeDef].IsValueType;

    public IReadOnlyList<MethodSymbol> MethodsNamed(TypeRef receiver, string name, IReadOnlyList<TypeRef> methodArgs)
    {
        var result = new List<MethodSymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var owner in Hierarchy(receiver))
            foreach (int method in MethodIndicesOf(owner.TypeDef))
            {
                if (Program.Methods[method].Name != name || !IsGenericMethodDefinition(Program.Methods[method].Def)) continue;
                if (MethodOf(method, owner, methodArgs) is not { } symbol) continue;
                if (seen.Add(SignatureKey(symbol))) result.Add(symbol);
            }
        return result;
    }

    public IReadOnlyList<MethodSymbol> GenericMethodsInferred(TypeRef receiver, string name, IReadOnlyList<CsType> argumentTypes)
    {
        var result = new List<MethodSymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var owner in Hierarchy(receiver))
            foreach (int method in MethodIndicesOf(owner.TypeDef))
            {
                if (Program.Methods[method].Name != name || !IsGenericMethodDefinition(Program.Methods[method].Def)) continue;
                if (InferMethodArguments(method, argumentTypes) is not { } inferred) continue;
                if (MethodOf(method, owner, inferred) is not { } symbol) continue;
                if (seen.Add(SignatureKey(symbol))) result.Add(symbol);
            }
        return result;
    }

    private List<TypeRef>? InferMethodArguments(int methodIndex, IReadOnlyList<CsType> argumentTypes)
    {
        var definition = Program.Methods[methodIndex].Def;
        if (definition.ParameterCount != argumentTypes.Count) return null;
        var inferred = new TypeRef?[Program.Meta.GenericContainers[definition.GenericContainerIndex].TypeArgc];
        for (int k = 0; k < argumentTypes.Count; k++)
        {
            if (TypeAt(Program.Meta.Parameters[definition.ParameterStart + k].TypeIndex) is not { } parameter) return null;
            if (!Unify(parameter, argumentTypes[k], inferred)) return null;
        }
        if (inferred.Any(type => type is null)) return null;
        return inferred.Select(type => type!).ToList();
    }

    private bool Unify(TypeRef parameter, CsType argument, TypeRef?[] inferred)
    {
        if (parameter.Code == Et.MVar)
        {
            int position = GenericPosition(parameter.GenericParam);
            if (position < 0 || position >= inferred.Length) return false;
            if (argument.Kind is CsTypeKind.Array or CsTypeKind.Null || ClassRefOf(argument) is not { } reference) return false;
            if (inferred[position] is { } previous) return KeyOf(previous) == KeyOf(reference);
            inferred[position] = reference;
            return true;
        }
        if (parameter.Code == Et.SzArray && argument.Kind == CsTypeKind.Array && argument.Element is { } element && parameter.Element is { } elementType)
            return Unify(elementType, element, inferred);
        return true;
    }

    public MethodSymbol? MethodOf(int methodIndex, TypeRef declaring, IReadOnlyList<TypeRef> methodArgs)
    {
        if (methodIndex < 0 || methodIndex >= Program.Methods.Length) return null;
        var meta = Program.Meta;
        var info = Program.Methods[methodIndex];
        var definition = info.Def;
        bool genericDefinition = IsGenericMethodDefinition(definition);
        if (genericDefinition && methodArgs.Count == 0) return null;
        var classArgs = declaring.Args;
        var parameters = new List<CsType>();
        var byRef = new List<bool>();
        var names = new List<string>();
        var defaults = new List<OptionalValue?>();
        for (int k = 0; k < definition.ParameterCount; k++)
        {
            var parameter = meta.Parameters[definition.ParameterStart + k];
            var type = TypeAt(parameter.TypeIndex);
            if (type is null) return null;
            var substituted = Substitute(type, classArgs, methodArgs);
            if (Describe(substituted) is not { } described) return null;
            parameters.Add(described);
            byRef.Add(substituted.ByRef);
            names.Add(meta.GetString(parameter.NameIndex));
            defaults.Add(substituted.ByRef ? null : DefaultOf(definition.ParameterStart + k, type));
        }
        var returnType = TypeAt(definition.ReturnType);
        if (returnType is null || Describe(Substitute(returnType, classArgs, methodArgs)) is not { } ret) return null;
        GenericMethodInfo? instance = null;
        if (genericDefinition)
        {
            if (FindGenericMethod(methodIndex, classArgs, methodArgs) is not { } found) return null;
            instance = found;
        }
        return new MethodSymbol(
            methodIndex,
            info.TypeIndex,
            info.Name,
            (definition.Flags & 0x10) != 0,
            (definition.Flags & 0x40) != 0,
            (definition.Flags & 0x400) != 0,
            ret,
            parameters,
            byRef,
            instance)
        {
            ParameterNames = names,
            ParameterDefaults = defaults,
        };
    }

    private OptionalValue? DefaultOf(int parameterIndex, TypeRef type)
    {
        _constants ??= new Constants(Program);
        if ((Program.ParamAttrs(parameterIndex) & 0x1000) == 0 || !_constants.TryParamDefault(parameterIndex, out var stored)) return null;
        var value = _constants.Read(type, stored.DataIndex);
        if (value is null && stored.DataIndex >= 0) return null;
        return new OptionalValue(value);
    }

    private bool IsGenericMethodDefinition(MethodDef definition)
    {
        var containers = Program.Meta.GenericContainers;
        return definition.GenericContainerIndex >= 0 && definition.GenericContainerIndex < containers.Length && containers[definition.GenericContainerIndex].IsMethod != 0;
    }

    public IEnumerable<int> MethodIndicesOf(int typeDef)
    {
        if (typeDef < 0 || typeDef >= Program.Meta.Types.Length) yield break;
        var definition = Program.Meta.Types[typeDef];
        for (int k = 0; k < definition.MethodCount; k++) yield return definition.MethodStart + k;
    }

    public IReadOnlyList<MethodSymbol> MethodsNamed(TypeRef receiver, string name)
    {
        var result = new List<MethodSymbol>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var owner in Hierarchy(receiver))
            foreach (int method in MethodIndicesOf(owner.TypeDef))
            {
                if (Program.Methods[method].Name != name) continue;
                if (MethodOf(method, owner, Array.Empty<TypeRef>()) is not { } symbol) continue;
                if (seen.Add(SignatureKey(symbol))) result.Add(symbol);
            }
        return result;
    }

    public IReadOnlyList<MethodSymbol> ConstructorsOf(TypeRef type)
    {
        var result = new List<MethodSymbol>();
        foreach (int method in MethodIndicesOf(type.TypeDef))
        {
            if (Program.Methods[method].Name != ".ctor") continue;
            if (MethodOf(method, type, Array.Empty<TypeRef>()) is { } symbol) result.Add(symbol);
        }
        return result;
    }

    public string SignatureKey(MethodSymbol symbol) =>
        symbol.Name + "(" + string.Join(",", symbol.ParameterTypes.Select(p => KeyOf(RefOf(p)))) + ")";

    public IReadOnlyList<FieldSymbol> FieldsNamed(TypeRef receiver, string name)
    {
        var result = new List<FieldSymbol>();
        foreach (var owner in Hierarchy(receiver))
        {
            if (owner.TypeDef < 0 || owner.TypeDef >= Program.Meta.Types.Length) continue;
            var definition = Program.Meta.Types[owner.TypeDef];
            for (int k = 0; k < definition.FieldCount; k++)
            {
                int field = definition.FieldStart + k;
                if (!IsNamedField(Program.Meta.GetString(Program.Meta.Fields[field].NameIndex), name)) continue;
                var type = TypeAt(Program.Meta.Fields[field].TypeIndex);
                if (type is null || Describe(Substitute(type, owner.Args, Array.Empty<TypeRef>())) is not { } described) continue;
                bool isStatic = (Program.FieldAttributes(field) & 0x10) != 0;
                int offset = isStatic ? -1 : Program.FieldOffset(owner.TypeDef, k);
                result.Add(new FieldSymbol(field, owner.TypeDef, name, described, isStatic, offset));
            }
        }
        return result;
    }

    private static bool IsNamedField(string raw, string name) =>
        raw == name || (raw.StartsWith('<') && raw.EndsWith(">k__BackingField", StringComparison.Ordinal) && CSharpIdentifier.Legal(raw) == name);

    public IReadOnlyList<PropertySymbol> PropertiesNamed(TypeRef receiver, string name)
    {
        var result = new List<PropertySymbol>();
        foreach (var owner in Hierarchy(receiver))
        {
            if (owner.TypeDef < 0 || owner.TypeDef >= Program.Meta.Types.Length) continue;
            var definition = Program.Meta.Types[owner.TypeDef];
            for (int k = 0; k < definition.PropertyCount; k++)
            {
                int index = definition.PropertyStart + k;
                if (index < 0 || index >= Program.Meta.Properties.Length) break;
                var property = Program.Meta.Properties[index];
                if (Program.Meta.GetString(property.NameIndex) != name) continue;
                var getter = property.Get >= 0 ? MethodOf(definition.MethodStart + property.Get, owner, Array.Empty<TypeRef>()) : null;
                var setter = property.Set >= 0 ? MethodOf(definition.MethodStart + property.Set, owner, Array.Empty<TypeRef>()) : null;
                if (setter is { ParameterTypes.Count: 0 }) setter = null;
                if (getter is null && setter is null) continue;
                var type = getter?.ReturnType ?? setter!.ParameterTypes[^1];
                result.Add(new PropertySymbol(index, owner.TypeDef, name, type, getter, setter));
            }
        }
        return result;
    }

}
