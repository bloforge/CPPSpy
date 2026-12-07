namespace CppSpy.Core.Il2Cpp;

public sealed record HierarchyType(int Index, int Parent, IReadOnlyList<int> Interfaces, bool IsInterface);

public sealed record HierarchyMethod(int Index, int Type, string Name, string Signature, bool IsVirtual, bool IsStatic, bool IsNewSlot);

public sealed class TypeHierarchy
{
    private static readonly int[] None = Array.Empty<int>();
    private readonly Dictionary<int, HierarchyType> _types = new();
    private readonly Dictionary<int, HierarchyMethod> _methods = new();
    private readonly Dictionary<int, List<int>> _methodsOfType = new();
    private readonly Dictionary<int, List<int>> _children = new();
    private readonly Dictionary<int, List<int>> _implementers = new();
    private readonly Dictionary<int, int> _overrides = new();
    private readonly Dictionary<int, List<int>> _overriders = new();

    public TypeHierarchy(IEnumerable<HierarchyType> types, IEnumerable<HierarchyMethod> methods)
    {
        foreach (var type in types) _types.TryAdd(type.Index, type);
        foreach (var method in methods)
        {
            if (!_methods.TryAdd(method.Index, method)) continue;
            Add(_methodsOfType, method.Type, method.Index);
        }
        foreach (var type in _types.Values.OrderBy(t => t.Index))
            if (type.Parent != type.Index && _types.ContainsKey(type.Parent)) Add(_children, type.Parent, type.Index);
        foreach (var type in _types.Values.OrderBy(t => t.Index))
        {
            if (type.IsInterface) continue;
            foreach (var iface in Interfaces(type.Index))
                if (_types.TryGetValue(iface, out var target) && target.IsInterface) Add(_implementers, iface, type.Index);
        }
        foreach (var type in _types.Values.OrderBy(t => t.Index))
            if (!type.IsInterface) LinkOverrides(type.Index);
    }

    public IReadOnlyList<int> Bases(int type)
    {
        var result = new List<int>();
        var seen = new HashSet<int> { type };
        int parent = _types.TryGetValue(type, out var self) ? self.Parent : -1;
        while (_types.ContainsKey(parent) && seen.Add(parent))
        {
            result.Add(parent);
            parent = _types[parent].Parent;
        }
        return result;
    }

    public IReadOnlyList<int> Interfaces(int type)
    {
        var result = new List<int>();
        var seen = new HashSet<int>();
        var pending = new Queue<int>();
        foreach (var owner in new[] { type }.Concat(Bases(type)))
            if (_types.TryGetValue(owner, out var ownerType)) foreach (var iface in ownerType.Interfaces) pending.Enqueue(iface);
        while (pending.Count > 0)
        {
            int iface = pending.Dequeue();
            if (!_types.TryGetValue(iface, out var target) || !seen.Add(iface)) continue;
            result.Add(iface);
            foreach (var inherited in target.Interfaces) pending.Enqueue(inherited);
        }
        return result;
    }

    public IReadOnlyList<int> DerivedTypes(int type) => _children.TryGetValue(type, out var list) ? list : None;

    public IReadOnlyList<int> Implementers(int iface) => _implementers.TryGetValue(iface, out var list) ? list : None;

    public int? OverriddenMethod(int method) => _overrides.TryGetValue(method, out var baseMethod) ? baseMethod : null;

    public IReadOnlyList<int> Overriders(int method) => _overriders.TryGetValue(method, out var list) ? list : None;

    public IReadOnlyList<int> MethodsOf(int type) => _methodsOfType.TryGetValue(type, out var list) ? list : None;

    private void LinkOverrides(int type)
    {
        var bases = Bases(type);
        foreach (var methodIndex in MethodsOf(type))
        {
            var method = _methods[methodIndex];
            if (method.IsStatic || !method.IsVirtual || method.IsNewSlot) continue;
            if (FindMethod(bases, method, virtualOnly: true) is { } baseMethod) Link(methodIndex, baseMethod);
        }
        var chain = new[] { type }.Concat(bases).ToList();
        foreach (var iface in Interfaces(type))
            foreach (var ifaceMethod in MethodsOf(iface))
            {
                var interfaceMethod = _methods[ifaceMethod];
                if (interfaceMethod.IsStatic || !interfaceMethod.IsVirtual) continue;
                if (FindMethod(chain, interfaceMethod, virtualOnly: false) is { } implementation) Link(implementation, ifaceMethod);
            }
    }

    private int? FindMethod(IEnumerable<int> types, HierarchyMethod wanted, bool virtualOnly)
    {
        foreach (var type in types)
            foreach (var index in MethodsOf(type))
            {
                var candidate = _methods[index];
                if (candidate.Name == wanted.Name && candidate.Signature == wanted.Signature && !candidate.IsStatic && (!virtualOnly || candidate.IsVirtual))
                    return index;
            }
        return null;
    }

    private void Link(int overrider, int baseMethod)
    {
        if (overrider == baseMethod || _overrides.ContainsKey(overrider)) return;
        _overrides[overrider] = baseMethod;
        Add(_overriders, baseMethod, overrider);
    }

    private static void Add(Dictionary<int, List<int>> map, int key, int value)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = new List<int>();
        list.Add(value);
    }

    public static TypeHierarchy Build(Il2CppProgram program)
    {
        var meta = program.Meta;
        var types = new List<HierarchyType>(meta.Types.Length);
        var methods = new List<HierarchyMethod>();
        for (int t = 0; t < meta.Types.Length; t++)
        {
            var def = meta.Types[t];
            var interfaces = new List<int>();
            for (int k = 0; k < def.InterfacesCount; k++)
            {
                int slot = def.InterfacesStart + k;
                if (slot >= 0 && slot < meta.Interfaces.Length && DefinitionOf(program, meta.Interfaces[slot]) is var iface && iface >= 0) interfaces.Add(iface);
            }
            types.Add(new HierarchyType(t, DefinitionOf(program, def.ParentIndex), interfaces, (def.Flags & 0x20) != 0));
            for (int k = 0; k < def.MethodCount; k++)
            {
                int index = def.MethodStart + k;
                if (index < 0 || index >= meta.Methods.Length) continue;
                var method = meta.Methods[index];
                methods.Add(new HierarchyMethod(index, t, meta.GetString(method.NameIndex), Signature(meta, method),
                    (method.Flags & 0x40) != 0, (method.Flags & 0x10) != 0, (method.Flags & 0x100) != 0));
            }
        }
        return new TypeHierarchy(types, methods);
    }

    private static int DefinitionOf(Il2CppProgram program, int typeIndex)
    {
        if (typeIndex < 0 || typeIndex >= program.TypeTable.Count) return -1;
        var type = program.TypeTable.Get(typeIndex);
        return type.Code is Et.Class or Et.ValueType or Et.GenericInst ? type.TypeDef : -1;
    }

    private static string Signature(Il2CppMetadata meta, MethodDef method)
    {
        var parts = new List<string>();
        for (int p = 0; p < method.ParameterCount; p++)
        {
            int slot = method.ParameterStart + p;
            if (slot >= 0 && slot < meta.Parameters.Length) parts.Add(meta.Parameters[slot].TypeIndex.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        return string.Join(',', parts);
    }
}
