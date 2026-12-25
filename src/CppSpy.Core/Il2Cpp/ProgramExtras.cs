using System.Text;

namespace CppSpy.Core.Il2Cpp;

public enum TypeKind { Class, StaticClass, Struct, Interface, Enum, Delegate }

public sealed class ProgramIndex
{
    private readonly Il2CppProgram _p;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> _typeFull = new();
    private readonly Lazy<int[]> _fieldOwner;
    private readonly Lazy<HashSet<int>> _accessors;
    private readonly byte[] _kinds;

    public ProgramIndex(Il2CppProgram program)
    {
        _p = program;
        _kinds = new byte[program.Types.Length];
        _fieldOwner = new Lazy<int[]>(BuildFieldOwners, LazyThreadSafetyMode.ExecutionAndPublication);
        _accessors = new Lazy<HashSet<int>>(BuildAccessors, LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public TypeKind KindOf(int typeDef)
    {
        if (_kinds[typeDef] != 0) return (TypeKind)(_kinds[typeDef] - 1);
        TypeKind kind;
        var typeInfo = _p.Types[typeDef];
        if (typeInfo.IsInterface) kind = TypeKind.Interface;
        else if (typeInfo.IsEnum) kind = TypeKind.Enum;
        else if (typeInfo.IsValueType) kind = TypeKind.Struct;
        else if (typeInfo.Def.ParentIndex >= 0 && IsSystem(_p.TypeTable.Get(typeInfo.Def.ParentIndex), "MulticastDelegate")) kind = TypeKind.Delegate;
        else if (typeInfo.IsAbstract && typeInfo.IsSealed) kind = TypeKind.StaticClass;
        else kind = TypeKind.Class;
        _kinds[typeDef] = (byte)(kind + 1);
        return kind;
    }

    private bool IsSystem(TypeRef type, string name) =>
        type.TypeDef >= 0 && type.TypeDef < _p.Types.Length && _p.Types[type.TypeDef].Namespace == "System" && _p.Types[type.TypeDef].Name == name;

    public string TypeFullName(int typeDef)
    {
        return _typeFull.GetOrAdd(typeDef, key => _p.TypeName(key, full: true));
    }

    public int FieldOwner(int fieldIndex)
    {
        var owners = _fieldOwner.Value;
        return fieldIndex >= 0 && fieldIndex < owners.Length ? owners[fieldIndex] : -1;
    }

    public bool IsAccessor(int methodIndex) => _accessors.Value.Contains(methodIndex);

    private int[] BuildFieldOwners()
    {
        var offsets = new int[_p.Meta.Fields.Length];
        Array.Fill(offsets, -1);
        for (int typeIndex = 0; typeIndex < _p.Meta.Types.Length; typeIndex++)
        {
            var definition = _p.Meta.Types[typeIndex];
            for (int i = 0; i < definition.FieldCount; i++)
            {
                int globalFieldIndex = definition.FieldStart + i;
                if (globalFieldIndex >= 0 && globalFieldIndex < offsets.Length) offsets[globalFieldIndex] = typeIndex;
            }
        }
        return offsets;
    }

    private HashSet<int> BuildAccessors()
    {
        var accessors = new HashSet<int>();
        var metadata = _p.Meta;
        for (int typeIndex = 0; typeIndex < metadata.Types.Length; typeIndex++)
        {
            var definition = metadata.Types[typeIndex];
            for (int i = 0; i < definition.PropertyCount; i++)
            {
                int propertyIndex = definition.PropertyStart + i;
                if (propertyIndex < 0 || propertyIndex >= metadata.Properties.Length) continue;
                var property = metadata.Properties[propertyIndex];
                if (property.Get >= 0) accessors.Add(definition.MethodStart + property.Get);
                if (property.Set >= 0) accessors.Add(definition.MethodStart + property.Set);
            }
            for (int i = 0; i < definition.EventCount; i++)
            {
                int eventIndex = definition.EventStart + i;
                if (eventIndex < 0 || eventIndex >= metadata.Events.Length) continue;
                var eventDef = metadata.Events[eventIndex];
                if (eventDef.Add >= 0) accessors.Add(definition.MethodStart + eventDef.Add);
                if (eventDef.Remove >= 0) accessors.Add(definition.MethodStart + eventDef.Remove);
                if (eventDef.Raise >= 0) accessors.Add(definition.MethodStart + eventDef.Raise);
            }
        }
        return accessors;
    }

    public string MethodSignature(MethodInfo method, bool withReturn = true)
    {
        var builder = new StringBuilder();
        var definition = method.Def;
        bool isConstructor = method.Name is ".ctor" or ".cctor";
        if (withReturn && !isConstructor) builder.Append(_p.TypeTable.Name(definition.ReturnType)).Append(' ');
        builder.Append(isConstructor ? _p.Names.OverrideType(method.TypeIndex) ?? _p.Types[method.TypeIndex].Name : _p.Names.Method(method.Index));
        var genericParameters = _p.MethodGenericParams(method);
        if (genericParameters.Count > 0) builder.Append('<').Append(string.Join(", ", genericParameters)).Append('>');
        builder.Append('(');
        for (int i = 0; i < definition.ParameterCount; i++)
        {
            int parameterIndex = definition.ParameterStart + i;
            if (parameterIndex < 0 || parameterIndex >= _p.Meta.Parameters.Length) break;
            if (i > 0) builder.Append(", ");
            var parameter = _p.Meta.Parameters[parameterIndex];
            var type = _p.TypeTable.Get(parameter.TypeIndex);
            ushort attrs = _p.ParamAttrs(parameterIndex);
            if (type.ByRef) builder.Append((attrs & 2) != 0 && (attrs & 1) == 0 ? "out " : "ref ");
            builder.Append(_p.TypeTable.BareName(type)).Append(' ').Append(_p.Names.Param(parameterIndex, i));
        }
        return builder.Append(')').ToString();
    }

    public static string Access(ushort flags) => (flags & 7) switch
    {
        1 => "private",
        2 => "private protected",
        3 => "internal",
        4 => "protected",
        5 => "protected internal",
        6 => "public",
        _ => "",
    };
}
