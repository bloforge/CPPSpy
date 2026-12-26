using System.Text;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Tests;

internal sealed class BindingFixture
{
    private const ulong Base = 0x10000;
    private readonly List<Entry> _entries = new();
    private readonly List<TypeDef> _types = new();
    private readonly List<string> _typeNames = new();
    private readonly List<string> _typeNamespaces = new();
    private readonly List<int> _typeMethodStart = new();
    private readonly List<int> _typeFieldStart = new();
    private readonly List<int> _typePropertyStart = new();
    private readonly List<MethodDef> _methods = new();
    private readonly List<string> _methodNames = new();
    private readonly List<int> _methodTypes = new();
    private readonly List<ParamDef> _parameters = new();
    private readonly List<FieldDef> _fields = new();
    private readonly List<PropertyDef> _properties = new();
    private readonly List<FieldDefault> _defaults = new();
    private readonly List<ParamDefault> _parameterDefaults = new();
    private readonly List<byte> _defaultBytes = new();
    private readonly List<GenericContainerDef> _containers = new();
    private readonly List<GenericParamDef> _genericParams = new();
    private readonly Dictionary<string, int> _strings = new(StringComparer.Ordinal);
    private readonly MemoryStream _stringBytes = new();
    private readonly List<(int Method, int[] TypeDefs)> _instances = new();

    private sealed record Entry(byte Code, ulong Data, int Definition, int[] Args, uint Attrs);

    public BindingFixture()
    {
        Object = Primitive(Et.Object);
        String = Primitive(Et.String);
        Int = Primitive(Et.I4);
        Long = Primitive(Et.I8);
        Float = Primitive(Et.R4);
        Bool = Primitive(Et.Boolean);
        Void = Primitive(Et.Void);
        Byte = Primitive(Et.U1);
        Short = Primitive(Et.I2);
        Char = Primitive(Et.Char);
        SystemObject = Class("System", "Object", -1);
        SystemString = Class("System", "String", -1);
        SystemInt32 = Class("System", "Int32", -1, valueType: true);
        Player = Class("Game", "Player", SystemObject);
        Helper = Class("Game", "Helper", SystemObject);
        ListDefinition = Class("System.Collections.Generic", "List`1", SystemObject, arity: 1);
        Exception = Class("System", "Exception", SystemObject);
        Vector3 = Class("UnityEngine", "Vector3", -1, valueType: true);
        Field(Vector3, "x", Float);
        Field(Vector3, "y", Float);
        Field(Vector3, "z", Float);
    }

    public int Object { get; }
    public int String { get; }
    public int Int { get; }
    public int Long { get; }
    public int Float { get; }
    public int Bool { get; }
    public int Void { get; }
    public int SystemObject { get; }
    public int SystemString { get; }
    public int SystemInt32 { get; }
    public int Player { get; }
    public int Helper { get; }
    public int ListDefinition { get; }
    public int Byte { get; }
    public int Short { get; }
    public int Char { get; }
    public int Exception { get; }
    public int Vector3 { get; }

    public int ClassOf(int typeDef) => _types[typeDef].ByvalTypeIndex;

    public int ArrayOf(int element) => Add(new Entry(Et.SzArray, 0, -1, [element], 0));

    public int InstanceOf(int typeDef, params int[] arguments) =>
        Add(new Entry(Et.GenericInst, 0, _types[typeDef].ByvalTypeIndex, arguments, 0));

    public int NestedClass(int outer, string name, bool valueType = false)
    {
        int typeDef = Class(string.Empty, name, SystemObject, valueType);
        int outerContainer = _types[outer].GenericContainerIndex;
        var definition = _types[typeDef];
        _types[typeDef] = definition with { DeclaringTypeIndex = outer, GenericContainerIndex = outerContainer < 0 ? -1 : AddNestedContainer(typeDef, outerContainer) };
        return typeDef;
    }

    private int AddNestedContainer(int typeDef, int outerContainer)
    {
        _containers.Add(new GenericContainerDef(typeDef, _containers[outerContainer].TypeArgc, 0, _containers[outerContainer].GenericParameterStart));
        return _containers.Count - 1;
    }

    public int TypeParameter(int typeDef, int position)
    {
        int start = _containers[_types[typeDef].GenericContainerIndex].GenericParameterStart;
        return Add(new Entry(Et.Var, (ulong)(start + position), -1, Array.Empty<int>(), 0));
    }

    public int Typed(int type, uint attrs) => Add(_entries[type] with { Attrs = attrs });

    public int Class(string ns, string name, int parent, bool valueType = false, int arity = 0)
    {
        int typeDef = _types.Count;
        int byval = Add(new Entry(valueType ? Et.ValueType : Et.Class, (ulong)typeDef, -1, Array.Empty<int>(), 0));
        int containerIndex = -1;
        if (arity > 0)
        {
            containerIndex = _containers.Count;
            int start = _genericParams.Count;
            for (int i = 0; i < arity; i++) _genericParams.Add(new GenericParamDef(typeDef, Str("T" + i), 0, 0, (ushort)i, 0));
            _containers.Add(new GenericContainerDef(typeDef, arity, 0, start));
        }
        int parentIndex = parent < 0 ? -1 : _types[parent].ByvalTypeIndex;
        _types.Add(new TypeDef(
            NameIndex: Str(name),
            NamespaceIndex: Str(ns),
            ByvalTypeIndex: byval,
            DeclaringTypeIndex: -1,
            ParentIndex: parentIndex,
            ElementTypeIndex: -1,
            GenericContainerIndex: containerIndex,
            Flags: 0x00100001u,
            FieldStart: 0,
            MethodStart: 0,
            EventStart: 0,
            PropertyStart: 0,
            NestedTypesStart: 0,
            InterfacesStart: 0,
            VtableStart: 0,
            InterfaceOffsetsStart: 0,
            MethodCount: 0,
            PropertyCount: 0,
            FieldCount: 0,
            EventCount: 0,
            NestedTypeCount: 0,
            VtableCount: 0,
            InterfacesCount: 0,
            InterfaceOffsetsCount: 0,
            Bitfield: valueType ? 1u : 0u,
            Token: 0x02000000u + (uint)typeDef + 1));
        _typeNames.Add(name);
        _typeNamespaces.Add(ns);
        _typeMethodStart.Add(-1);
        _typeFieldStart.Add(-1);
        _typePropertyStart.Add(-1);
        return typeDef;
    }

    public int Enum(string ns, string name, int underlying)
    {
        int typeDef = Class(ns, name, -1, valueType: true);
        _types[typeDef] = _types[typeDef] with { Bitfield = 3u };
        Field(typeDef, "value__", underlying);
        return typeDef;
    }

    public int Method(int typeDef, string name, int returnType, bool isStatic = false, bool isVirtual = false, params (string Name, int Type)[] parameters)
    {
        if (_typeMethodStart[typeDef] < 0) _typeMethodStart[typeDef] = _methods.Count;
        int index = _methods.Count;
        int parameterStart = _parameters.Count;
        foreach (var (parameterName, type) in parameters) _parameters.Add(new ParamDef(Str(parameterName), 0, type));
        ushort flags = (ushort)((isStatic ? 0x10 : 0) | (isVirtual ? 0x40 : 0) | 0x06);
        _methods.Add(new MethodDef(Str(name), typeDef, returnType, 0, parameterStart, -1, 0x06000000u + (uint)index + 1, flags, 0, 0, (ushort)parameters.Length));
        _methodNames.Add(name);
        _methodTypes.Add(typeDef);
        var definition = _types[typeDef];
        _types[typeDef] = definition with { MethodCount = (ushort)(definition.MethodCount + 1), MethodStart = _typeMethodStart[typeDef] };
        return index;
    }

    public int Constant(int typeDef, string name, int type, params byte[] value)
    {
        int index = Field(typeDef, name, type, isStatic: true, isConstant: true);
        _defaults.Add(new FieldDefault(index, type, _defaultBytes.Count));
        _defaultBytes.AddRange(value);
        return index;
    }

    public void ParameterDefault(int method, int position, params byte[] value)
    {
        int index = _methods[method].ParameterStart + position;
        var parameter = _parameters[index];
        _parameters[index] = parameter with { TypeIndex = Typed(parameter.TypeIndex, _entries[parameter.TypeIndex].Attrs | 0x1000) };
        _parameterDefaults.Add(new ParamDefault(index, parameter.TypeIndex, value.Length == 0 ? -1 : _defaultBytes.Count));
        _defaultBytes.AddRange(value);
    }

    public int Field(int typeDef, string name, int type, bool isStatic = false, bool isConstant = false)
    {
        if (_typeFieldStart[typeDef] < 0) _typeFieldStart[typeDef] = _fields.Count;
        int index = _fields.Count;
        int fieldType = Typed(type, (isStatic ? 0x10u : 0u) | (isConstant ? 0x40u : 0u));
        _fields.Add(new FieldDef(Str(name), fieldType, 0x04000000u + (uint)index + 1));
        var definition = _types[typeDef];
        _types[typeDef] = definition with { FieldCount = (ushort)(definition.FieldCount + 1), FieldStart = _typeFieldStart[typeDef] };
        return index;
    }

    public int GenericContainer(int arity)
    {
        int containerIndex = _containers.Count;
        int start = _genericParams.Count;
        for (int i = 0; i < arity; i++) _genericParams.Add(new GenericParamDef(-1, Str("M" + i), 0, 0, (ushort)i, 0));
        _containers.Add(new GenericContainerDef(-1, arity, 1, start));
        return containerIndex;
    }

    public int MethodTypeParameter(int container, int position) =>
        Add(new Entry(Et.MVar, (ulong)(_containers[container].GenericParameterStart + position), -1, Array.Empty<int>(), 0));

    public int GenericMethod(int typeDef, string name, int returnType, int container, params (string Name, int Type)[] parameters)
    {
        int method = Method(typeDef, name, returnType, false, false, parameters);
        _containers[container] = _containers[container] with { OwnerIndex = method };
        _methods[method] = _methods[method] with { GenericContainerIndex = container };
        return method;
    }

    public void GenericInstance(int method, params int[] typeDefs) => _instances.Add((method, typeDefs));

    public int Property(int typeDef, string name, int getter, int setter)
    {
        if (_typePropertyStart[typeDef] < 0) _typePropertyStart[typeDef] = _properties.Count;
        int index = _properties.Count;
        int start = _typeMethodStart[typeDef];
        _properties.Add(new PropertyDef(Str(name), getter < 0 ? -1 : getter - start, setter < 0 ? -1 : setter - start, 0, 0x17000000u + (uint)index + 1));
        var definition = _types[typeDef];
        _types[typeDef] = definition with { PropertyCount = (ushort)(definition.PropertyCount + 1), PropertyStart = _typePropertyStart[typeDef] };
        return index;
    }

    public Il2CppProgram Build()
    {
        int imageName = Str("Assembly-CSharp.dll");
        var memory = new byte[1 << 17];
        int cursor = 0;
        ulong Alloc(int size)
        {
            cursor = (cursor + 7) & ~7;
            ulong address = Base + (ulong)cursor;
            cursor += size;
            return address;
        }
        void Put(ulong address, ulong value) => BitConverter.GetBytes(value).CopyTo(memory, (int)(address - Base));
        void PutU32(ulong address, uint value) => BitConverter.GetBytes(value).CopyTo(memory, (int)(address - Base));

        var addresses = new ulong[_entries.Count];
        for (int i = 0; i < _entries.Count; i++) addresses[i] = Alloc(16);
        for (int i = 0; i < _entries.Count; i++)
        {
            var entry = _entries[i];
            ulong data = entry.Data;
            if (entry.Code == Et.GenericInst)
            {
                ulong generic = Alloc(16), inst = Alloc(16), argv = Alloc(8 * entry.Args.Length);
                Put(generic, addresses[entry.Definition]);
                Put(generic + 8, inst);
                PutU32(inst, (uint)entry.Args.Length);
                Put(inst + 8, argv);
                for (int a = 0; a < entry.Args.Length; a++) Put(argv + (ulong)a * 8, addresses[entry.Args[a]]);
                data = generic;
            }
            else if (entry.Code == Et.SzArray)
                data = addresses[entry.Args[0]];
            Put(addresses[i], data);
            PutU32(addresses[i] + 8, ((uint)entry.Code << 16) | entry.Attrs);
        }
        ulong table = Alloc(8 * Math.Max(1, _entries.Count));
        for (int i = 0; i < _entries.Count; i++) Put(table + (ulong)i * 8, addresses[i]);

        var metadata = new Il2CppMetadata
        {
            Version = 29,
            Data = [.. _stringBytes.ToArray(), .. _defaultBytes],
            StringOffset = 0,
            StringSize = (int)_stringBytes.Length,
            StringLiteralDataOffset = (int)_stringBytes.Length,
            DefaultDataOffset = (int)_stringBytes.Length,
            DefaultDataSize = _defaultBytes.Count,
            Types = _types.ToArray(),
            Methods = _methods.ToArray(),
            Fields = _fields.ToArray(),
            Parameters = _parameters.ToArray(),
            Properties = _properties.ToArray(),
            Events = Array.Empty<EventDef>(),
            GenericContainers = _containers.ToArray(),
            GenericParams = _genericParams.ToArray(),
            GenericConstraints = Array.Empty<int>(),
            NestedTypes = Array.Empty<int>(),
            Interfaces = Array.Empty<int>(),
            VtableMethods = Array.Empty<uint>(),
            InterfaceOffsets = Array.Empty<InterfaceOffsetPair>(),
            Images = [new ImageDef(imageName, 0, 0, (uint)_types.Count, 0, 0, -1, 0, 0, 0)],
            Assemblies = Array.Empty<AssemblyDef>(),
            FieldDefaults = _defaults.ToArray(),
            ParamDefaults = _parameterDefaults.ToArray(),
            StringLiterals = Array.Empty<StringLiteralDef>(),
            FieldRefs = Array.Empty<FieldRef>(),
        };
        var image = new BinaryImage
        {
            Path = "libil2cpp.so",
            BaseAddr = Base,
            Sections = Array.Empty<Section>(),
            Segments = [new Segment("LOAD", Base, 0, (ulong)memory.Length, (ulong)memory.Length, "RX")],
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = memory,
        };
        var registration = new Il2CppRegistration { Modules = [], Types = table, TypesCount = _entries.Count };
        var reader = new PtrReader(image);
        var types = new TypeInfo[_types.Count];
        for (int t = 0; t < types.Length; t++)
            types[t] = new TypeInfo { Index = t, RawName = _typeNames[t], Namespace = _typeNamespaces[t], ImageIndex = 0, Def = _types[t] };
        for (int t = 0; t < types.Length; t++)
        {
            if (_types[t].DeclaringTypeIndex < 0) continue;
            types[t].DeclaringIndex = _types[t].DeclaringTypeIndex;
            types[_types[t].DeclaringTypeIndex].Nested.Add(t);
        }
        var methods = new MethodInfo[_methods.Count];
        for (int m = 0; m < methods.Length; m++)
            methods[m] = new MethodInfo { Index = m, TypeIndex = _methodTypes[m], Name = _methodNames[m], Def = _methods[m], Address = 0x20000 + (ulong)m * 0x100 };
        var program = new Il2CppProgram
        {
            Image = image,
            Meta = metadata,
            Reg = registration,
            Rd = reader,
            TypeTable = new TypeTable(reader, registration, metadata),
            Images = [new ImageInfo { Index = 0, Name = "Assembly-CSharp.dll", FirstType = 0, TypeCount = types.Length }],
            Types = types,
            Methods = methods,
        };
        SetGenericMethods(program);
        return program;
    }

    private void SetGenericMethods(Il2CppProgram program)
    {
        var instances = _instances.Select((instance, i) => new GenericMethodInfo
        {
            SpecIndex = i,
            MethodDefIndex = instance.Method,
            ClassArgs = Array.Empty<TypeRef>(),
            MethodArgs = instance.TypeDefs.Select(typeDef => new TypeRef { Code = Et.Class, TypeDef = typeDef }).ToArray(),
        }).ToArray();
        typeof(Il2CppProgram).GetProperty(nameof(Il2CppProgram.GenericMethods))!.GetSetMethod(true)!.Invoke(program, [instances]);
    }

    public ScriptSymbols Symbols() => new(Build());

    private int Primitive(byte code) => Add(new Entry(code, 0, -1, Array.Empty<int>(), 0));

    private int Add(Entry entry)
    {
        _entries.Add(entry);
        return _entries.Count - 1;
    }

    private int Str(string text)
    {
        if (_strings.TryGetValue(text, out int offset)) return offset;
        offset = (int)_stringBytes.Length;
        _stringBytes.Write(Encoding.UTF8.GetBytes(text + "\0"));
        _strings[text] = offset;
        return offset;
    }
}
