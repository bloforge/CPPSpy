using System.Globalization;
using System.Text;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Il2Cpp;

public sealed class CSharpOptions
{
    public bool Annotations { get; set; } = true;

    public bool EmitUsings { get; set; } = true;

    public bool EmitHeader { get; set; } = true;

    public bool ShowAccessorMethods { get; set; }

    public Func<MethodInfo, IReadOnlyList<string>?>? BodyProvider { get; set; }

    public Func<MethodInfo, SourceBuilder, CSharpWriter, bool>? BodyWriter { get; set; }

    public IReadOnlyDictionary<int, MethodCalls>? CallAnalysis { get; set; }

    public bool CompileSafe { get; set; }

    public Func<int, IReadOnlyDictionary<string, string>>? ParameterRenames { get; set; }
}

public sealed class CSharpWriter
{
    private readonly Il2CppProgram _p;
    private readonly CSharpOptions _o;
    private readonly Constants _consts;
    private readonly CustomAttributeAnalyzer _attributes;

    public CSharpWriter(Il2CppProgram program, CSharpOptions? options = null)
    {
        _p = program;
        _o = options ?? new CSharpOptions();
        _consts = new Constants(program);
        _attributes = new CustomAttributeAnalyzer(program, _consts, _o.CompileSafe);
        foreach (var method in program.Methods)
            if (method.Address != 0) _addressCounts[method.Address] = _addressCounts.GetValueOrDefault(method.Address) + 1;
    }

    private readonly Dictionary<ulong, int> _addressCounts = new();

    public Constants Constants => _consts;

    public bool CompileSafe => _o.CompileSafe;

    public Func<int, IReadOnlyDictionary<string, string>>? ParameterRenames => _o.ParameterRenames;

    private SourceBuilder _sb = new();
    private HashSet<string> _qualify = new();
    private readonly Dictionary<string, HashSet<string>> _simpleNames = new();
    private readonly HashSet<string> _usings = new();
    private string _currentNamespace = "";
    private bool _collect;
    private bool Labels => _o.Annotations;

    public SourceDoc WriteType(int typeDef)
    {
        _simpleNames.Clear();
        _usings.Clear();
        _qualify = new HashSet<string>();
        _collect = true;
        _sb = new SourceBuilder();
        EmitTypeFile(typeDef, includeUsings: false);

        foreach (var (name, spaces) in _simpleNames)
            if (spaces.Count > 1) _qualify.Add(name);
        QualifyClashes();
        var needed = new SortedSet<string>(_usings.Where(u => u.Length > 0 && u != _p.Types[typeDef].Namespace), UsingComparer.Instance);

        _collect = false;
        _sb = new SourceBuilder();
        _pendingUsings = needed;
        EmitTypeFile(typeDef, includeUsings: true);
        return _sb.Build();
    }

    public SourceDoc WriteMethod(int methodIndex)
    {
        var method = _p.Methods[methodIndex];
        _simpleNames.Clear();
        _usings.Clear();
        _qualify = new HashSet<string>();
        _collect = true;
        _sb = new SourceBuilder();
        EmitMethodFile(method);
        foreach (var (name, spaces) in _simpleNames)
            if (spaces.Count > 1) _qualify.Add(name);
        QualifyClashes();

        _collect = false;
        _sb = new SourceBuilder();
        EmitMethodFile(method);
        return _sb.Build();
    }

    private void QualifyClashes()
    {
        foreach (var (name, spaces) in _simpleNames)
            if (ClashesWithSystemUsing(name, spaces, SystemTypeKeys(), _usings.Contains("System"))) _qualify.Add(name);
    }

    internal static bool ClashesWithSystemUsing(string key, IReadOnlySet<string> namespaces, IReadOnlySet<string> systemKeys, bool systemUsed) =>
        systemUsed && systemKeys.Contains(key) && namespaces.Any(ns => ns != "System");

    private HashSet<string> SystemTypeKeys() => _systemTypeKeys ??= _p.Types
        .Where(type => type.Namespace == "System" && type.DeclaringIndex < 0)
        .Select(type => _p.TypeTable.Chain(type.Index)[0])
        .Select(level => level.Name + "`" + level.OwnCount)
        .ToHashSet(StringComparer.Ordinal);

    private HashSet<string>? _systemTypeKeys;

    private void EmitMethodFile(MethodInfo method)
    {
        var typeInfo = _p.Types[method.TypeIndex];
        _currentNamespace = typeInfo.Namespace;
        string image = typeInfo.ImageIndex >= 0 ? _p.Images[typeInfo.ImageIndex].Name : "";
        _sb.Write("// ");
        WriteType(new TypeRef { Code = typeInfo.IsValueType ? Et.ValueType : Et.Class, TypeDef = method.TypeIndex });
        _sb.Line(image.Length > 0 ? $"  ({image})" : "");
        EmitMethod(method.TypeIndex, method);
    }

    public void WriteTypeRef(TypeRef type) => WriteType(type);

    private SortedSet<string> _pendingUsings = new();

    private void EmitTypeFile(int typeDef, bool includeUsings)
    {
        var typeInfo = _p.Types[typeDef];
        var image = typeInfo.ImageIndex >= 0 ? _p.Images[typeInfo.ImageIndex] : null;
        if (_o.Annotations && _o.EmitHeader)
        {
            if (image is not null) _sb.Line($"// {image.Name}");
            _sb.Line($"// Token: 0x{typeInfo.Def.Token:X8}  TypeDefIndex: {typeDef}");
        }
        if (includeUsings && _o.EmitUsings && _pendingUsings.Count > 0)
        {
            foreach (var usingName in _pendingUsings) _sb.Line($"using {CSharpIdentifier.Qualified(usingName, CompileSafe)};");
            _sb.Line();
        }

        _currentNamespace = typeInfo.Namespace;

        var chain = new List<int>();
        for (int current = typeDef; current >= 0; current = _p.Types[current].DeclaringIndex) chain.Insert(0, current);
        int outermost = chain[0];
        string ns = _p.Types[outermost].Namespace;
        if (ns.Length > 0) { _sb.Line($"namespace {string.Join(".", ns.Split('.').Select(Identifier))}"); _sb.Line("{"); _sb.Indent(); }
        EmitType(outermost, onlyPathTo: chain, depth: 0);
        if (ns.Length > 0) { _sb.Unindent(); _sb.Line("}"); }
    }

    private void EmitType(int typeDef, List<int>? onlyPathTo, int depth)
    {
        var typeInfo = _p.Types[typeDef];
        var definition = typeInfo.Def;
        _sb.AnchorType(typeDef);
        EmitAttributes(definition.Token, typeDef, new AttributeTarget(_p.Types[typeDef].Name, IsType: true, InGeneratedType: typeInfo.DeclaringIndex >= 0 && IsGenerated(typeInfo.DeclaringIndex), InStaticClass: typeInfo.IsAbstract && typeInfo.IsSealed, IsScriptableObject: Derives(typeDef, "UnityEngine", "ScriptableObject"), HasIndexer: HasIndexer(typeDef)));

        string kind = Kind(typeInfo, out bool isDelegate);
        var header = new StringBuilder();
        header.Append(TypeModifiers(typeInfo, kind));

        if (isDelegate)
        {
            EmitDelegate(typeDef, header.ToString());
            return;
        }

        _sb.Write(header.ToString());
        _sb.Write(kind + " ");
        _sb.Ref(DisplayNameWithParams(typeDef), RefKind.Type, typeDef);

        var bases = new List<Action>();
        if (kind == "enum")
        {
            var underlyingCode = (byte)_consts.UnderlyingCode(typeDef);
            string underlyingName = underlyingCode switch { Et.U1 => "byte", Et.I1 => "sbyte", Et.I2 => "short", Et.U2 => "ushort", Et.U4 => "uint", Et.I8 => "long", Et.U8 => "ulong", _ => "int" };
            if (underlyingName != "int") bases.Add(() => _sb.Write(underlyingName));
        }
        else
        {
            if (definition.ParentIndex >= 0 && kind == "class")
            {
                var parent = _p.TypeTable.Get(definition.ParentIndex);
                if (parent.Code != Et.Object && !IsSystem(parent, "Object")) bases.Add(() => WriteType(parent));
            }
        }
        for (int i = 0; i < definition.InterfacesCount; i++)
        {
            int interfaceIndex = definition.InterfacesStart + i;
            if (interfaceIndex < 0 || interfaceIndex >= _p.Meta.Interfaces.Length) continue;
            var interfaceType = _p.TypeTable.Get(_p.Meta.Interfaces[interfaceIndex]);
            bases.Add(() => WriteType(interfaceType));
        }
        if (bases.Count > 0)
        {
            _sb.Write(" : ");
            for (int i = 0; i < bases.Count; i++) { if (i > 0) _sb.Write(", "); bases[i](); }
        }
        WriteConstraints(typeDef);
        _sb.Line();
        _sb.Line("{");
        _sb.Indent();

        if (kind == "enum") EmitEnumBody(typeDef);
        else EmitMembers(typeDef, onlyPathTo, depth);

        _sb.Unindent();
        _sb.Line("}");
    }

    private void EmitAttributes(uint token, int typeDef, AttributeTarget target)
    {
        foreach (var attribute in _attributes.Describe(token, _p.Types[typeDef].ImageIndex))
        {
            if (CompileSafe && Decompiler.ExtensionMethods.IsExtensionAttribute(attribute)) continue;
            if (!AttributeNoise.IsHidden(attribute, target)) _sb.Line(attribute);
        }
    }

    private bool IsGenerated(int typeDef) => _p.Types[typeDef].RawName.StartsWith('<');

    private bool Derives(int typeDef, string ns, string name)
    {
        for (int current = typeDef, depth = 0; current >= 0 && current < _p.Types.Length && depth < 64; depth++)
        {
            var info = _p.Types[current];
            if (info.Namespace == ns && info.RawName == name) return true;
            if (info.Def.ParentIndex < 0) return false;
            current = _p.TypeTable.Get(info.Def.ParentIndex).TypeDef;
        }
        return false;
    }

    private void EmitDelegate(int typeDef, string modifiers)
    {
        var invoke = _p.TypeMethods(typeDef).Select(i => _p.Methods[i]).FirstOrDefault(m => m.Name == "Invoke");
        _sb.Write(modifiers.Replace("sealed ", "")).Write("delegate ");
        if (invoke is null) { _sb.Ref(DisplayNameWithParams(typeDef), RefKind.Type, typeDef).Line("();"); return; }
        WriteType(_p.TypeTable.Get(invoke.Def.ReturnType));
        _sb.Write(" ").Ref(DisplayNameWithParams(typeDef), RefKind.Type, typeDef).Write("(");
        WriteParameters(invoke);
        _sb.Write(")");
        WriteConstraints(typeDef);
        _sb.Line(";");
    }

    private void EmitEnumBody(int typeDef)
    {
        var definition = _p.Meta.Types[typeDef];
        var underlyingType = new TypeRef { Code = _consts.UnderlyingCode(typeDef) };
        for (int i = 0; i < definition.FieldCount; i++)
        {
            int fieldIndex = definition.FieldStart + i;
            if ((_p.FieldAttributes(fieldIndex) & 0x40) == 0) continue;
            _sb.AnchorField(fieldIndex);
            _sb.Ref(Identifier(_p.FieldDisplayName(fieldIndex)), RefKind.Field, fieldIndex);
            if (_consts.TryFieldDefault(fieldIndex, out var defaultValue) && _consts.Read(underlyingType, defaultValue.DataIndex) is { } defaultConstant)
                _sb.Write(" = " + _consts.Format(underlyingType, defaultConstant));
            _sb.Line(",");
        }
    }

    private void EmitMembers(int typeDef, List<int>? onlyPathTo, int depth)
    {
        var typeInfo = _p.Types[typeDef];
        var definition = typeInfo.Def;
        bool first = true;
        void Gap() { if (!first) _sb.Line(); first = false; }

        var fields = OrderedFields(typeDef).Where(field => !IsClosureCache(typeDef, field.FieldIndex)).ToList();
        if (fields.Count > 0 && Labels) { Gap(); _sb.Line("// Fields"); }
        else if (fields.Count > 0) Gap();
        foreach (var (fieldIndex, indexInType) in fields)
        {
            EmitField(typeDef, fieldIndex, indexInType);
        }

        var accessors = new HashSet<int>();
        var propertyIndices = Enumerable.Range(definition.PropertyStart, definition.PropertyCount).Where(i => i >= 0 && i < _p.Meta.Properties.Length).ToList();
        if (propertyIndices.Count > 0) { Gap(); if (Labels) _sb.Line("// Properties"); }
        foreach (int propertyIndex in propertyIndices) EmitProperty(typeDef, propertyIndex, accessors);

        var eventIndices = Enumerable.Range(definition.EventStart, definition.EventCount).Where(i => i >= 0 && i < _p.Meta.Events.Length).ToList();
        if (eventIndices.Count > 0) { Gap(); if (Labels) _sb.Line("// Events"); }
        foreach (int eventIndex in eventIndices) EmitEvent(typeDef, eventIndex, accessors);

        var methodIndices = _p.TypeMethods(typeDef).Where(i => i >= 0 && i < _p.Methods.Length && (_o.ShowAccessorMethods || !accessors.Contains(i)) && !IsImplicitConstructor(typeDef, _p.Methods[i])).ToList();
        if (methodIndices.Count > 0) { Gap(); if (Labels) _sb.Line("// Methods"); }
        bool firstMethod = true;
        foreach (int methodIndex in methodIndices)
        {
            if (!firstMethod) _sb.Line();
            firstMethod = false;
            EmitMethod(typeDef, _p.Methods[methodIndex]);
        }

        var nestedTypes = typeInfo.Nested;
        if (nestedTypes.Count > 0)
        {
            foreach (int nestedIndex in nestedTypes)
            {
                if (onlyPathTo is not null && depth + 1 < onlyPathTo.Count && onlyPathTo[depth + 1] != nestedIndex) continue;
                if (onlyPathTo is not null && depth + 1 >= onlyPathTo.Count && depth > 0) continue;
                Gap();
                EmitType(nestedIndex, onlyPathTo, depth + 1);
            }
        }
    }

    private bool IsClosureCache(int typeDef, int fieldIndex) =>
        !CompileSafe && ImplicitMembers.IsClosureCache(_p.Types[typeDef].RawName, _p.Meta.GetString(_p.Meta.Fields[fieldIndex].NameIndex), (_p.FieldAttributes(fieldIndex) & 0x10) != 0);

    private bool IsImplicitConstructor(int typeDef, MethodInfo method)
    {
        if (method.Name == ".cctor") return (!CompileSafe && _p.Types[typeDef].RawName == "<>c") || IsEmptyBody(method);
        if (method.Name != ".ctor" || method.IsStatic) return false;
        int constructors = _p.TypeMethods(typeDef).Count(i => i >= 0 && i < _p.Methods.Length && _p.Methods[i].Name == ".ctor" && !_p.Methods[i].IsStatic);
        return ImplicitMembers.IsDefaultConstructorShape(method.Def.ParameterCount, method.Def.Flags & 7, _p.Types[typeDef].IsAbstract, constructors) && IsEmptyBody(method);
    }

    private bool IsEmptyBody(MethodInfo method)
    {
        if (_o.BodyWriter is not { } bodyWriter || method.Address == 0) return false;
        var saved = _sb;
        var scratch = new SourceBuilder();
        _sb = scratch;
        try
        {
            return bodyWriter(method, scratch, this) && ImplicitMembers.IsEmptyBody(scratch.Build().Text);
        }
        finally
        {
            _sb = saved;
        }
    }

    private List<(int FieldIndex, int IndexInType)> OrderedFields(int typeDef)
    {
        var fields = _p.TypeFields(typeDef).Select((fieldIndex, indexInType) => (FieldIndex: fieldIndex, IndexInType: indexInType)).ToList();
        return fields;
    }

    private void EmitField(int typeDef, int fieldIndex, int indexInType)
    {
        var field = _p.Meta.Fields[fieldIndex];
        ushort attrs = _p.FieldAttributes(fieldIndex);
        bool isStatic = (attrs & 0x10) != 0, isLiteral = (attrs & 0x40) != 0, isReadonly = (attrs & 0x20) != 0;
        var type = _p.TypeTable.Get(field.TypeIndex);

        EmitAttributes(field.Token, typeDef, new AttributeTarget(_p.Meta.GetString(field.NameIndex), IsField: true, IsStatic: isStatic || isLiteral, IsPublic: (attrs & 7) == 6, InGeneratedType: IsGenerated(typeDef)));
        _sb.AnchorField(fieldIndex);
        _sb.Write(FieldAccess(attrs));
        if (isLiteral) _sb.Write("const ");
        else
        {
            if (isStatic) _sb.Write("static ");
            if (isReadonly) _sb.Write("readonly ");
        }
        WriteType(type);
        string fieldName = _p.FieldDisplayName(fieldIndex);
        _sb.Write(" ").Ref(Identifier(fieldName), RefKind.Field, fieldIndex);
        if (isStatic && (attrs & 0x100) != 0 && _consts.StaticArrayInitialValue(fieldIndex, type) is { } initialValue)
            _sb.Write(" = " + Constants.FormatStaticArray(initialValue));
        else if ((isLiteral || (attrs & 0x8000) != 0) && _consts.TryFieldDefault(fieldIndex, out var defaultValue))
            _sb.Write(" = " + _consts.Format(type, _consts.Read(type, defaultValue.DataIndex)));
        _sb.Write(";");
        var comments = new List<string>();
        if (_o.Annotations && !isStatic && !isLiteral && _p.Meta.Types[typeDef].GenericContainerIndex < 0)
        {
            int offset = _p.FieldOffset(typeDef, indexInType);

            if (offset >= 0 && _p.Types[typeDef].IsValueType) offset = Math.Max(0, offset - 0x10);
            if (offset >= 0) comments.Add($"0x{offset:X}");
        }
        string rawName = _p.Meta.GetString(field.NameIndex);
        if (fieldName != rawName) comments.Add("was " + rawName);
        if (comments.Count > 0) _sb.Write(" // " + string.Join(", ", comments));
        _sb.Line();
    }

    private static string FieldAccess(ushort attrs) => (attrs & 7) switch
    {
        1 => "private ",
        2 => "private protected ",
        3 => "internal ",
        4 => "protected ",
        5 => "protected internal ",
        6 => "public ",
        _ => "",
    };

    private void EmitProperty(int typeDef, int propertyIndex, HashSet<int> accessors)
    {
        var property = _p.Meta.Properties[propertyIndex];
        var definition = _p.Meta.Types[typeDef];
        MethodInfo? get = property.Get >= 0 ? MethodAt(definition.MethodStart + property.Get) : null;
        MethodInfo? set = property.Set >= 0 ? MethodAt(definition.MethodStart + property.Set) : null;
        if (get is not null) accessors.Add(get.Index);
        if (set is not null) accessors.Add(set.Index);
        var representative = get ?? set;
        if (representative is null) return;

        var type = get is not null
            ? _p.TypeTable.Get(get.Def.ReturnType)
            : LastParamType(set!);
        bool indexer = get is { Def.ParameterCount: > 0 } || (get is null && set is { Def.ParameterCount: > 1 });

        if (_o.Annotations) WriteOffsets(representative);
        EmitAttributes(property.Token, typeDef, new AttributeTarget(_p.Names.Method(representative.Index), InGeneratedType: IsGenerated(typeDef)));
        _sb.AnchorMethod(representative.Index);
        _sb.Write(MethodModifiers(representative, typeDef, forProperty: true));
        WriteType(type);
        _sb.Write(" ");
        string name = _p.Names.Property(propertyIndex);
        if (indexer)
        {
            if (name.EndsWith(".Item", StringComparison.Ordinal)) _sb.Write(name[..^4]);
            _sb.Write("this[");
            WriteParameters(get ?? set!, skipLast: get is null);
            _sb.Write("]");
        }
        else _sb.Ref(Identifier(name), RefKind.Property, propertyIndex);

        _sb.Write(" { ");
        if (get is not null) { _sb.Ref(AccessorAccess(get, representative) + "get", RefKind.Method, get.Index).Write("; "); }
        if (set is not null) { _sb.Ref(AccessorAccess(set, representative) + "set", RefKind.Method, set.Index).Write("; "); }
        _sb.Line("}");
    }

    private string AccessorAccess(MethodInfo accessor, MethodInfo rep)
    {
        if (accessor == rep || (accessor.Def.Flags & 7) == (rep.Def.Flags & 7)) return "";
        return MethodAccess(accessor.Def.Flags).TrimEnd() is { Length: > 0 } a ? a + " " : "";
    }

    private void EmitEvent(int typeDef, int eventIndex, HashSet<int> accessors)
    {
        var eventDef = _p.Meta.Events[eventIndex];
        var definition = _p.Meta.Types[typeDef];
        MethodInfo? add = eventDef.Add >= 0 ? MethodAt(definition.MethodStart + eventDef.Add) : null;
        MethodInfo? remove = eventDef.Remove >= 0 ? MethodAt(definition.MethodStart + eventDef.Remove) : null;
        if (add is not null) accessors.Add(add.Index);
        if (remove is not null) accessors.Add(remove.Index);
        var representative = add ?? remove;
        if (eventDef.Raise >= 0 && MethodAt(definition.MethodStart + eventDef.Raise) is { } raise) accessors.Add(raise.Index);
        if (representative is null) return;

        if (_o.Annotations) WriteOffsets(representative);
        EmitAttributes(eventDef.Token, typeDef, new AttributeTarget(_p.Names.Event(eventIndex), InGeneratedType: IsGenerated(typeDef)));
        _sb.AnchorMethod(representative.Index);
        _sb.Write(MethodModifiers(representative, typeDef, forProperty: true)).Write("event ");
        WriteType(_p.TypeTable.Get(eventDef.TypeIndex));
        _sb.Write(" ").Ref(Identifier(_p.Names.Event(eventIndex)), RefKind.Event, eventIndex).Line(";");
    }

    private MethodInfo? MethodAt(int index) => index >= 0 && index < _p.Methods.Length ? _p.Methods[index] : null;

    private TypeRef LastParamType(MethodInfo method) =>
        method.Def.ParameterCount == 0 ? _p.TypeTable.Get(method.Def.ReturnType)
            : _p.TypeTable.Get(_p.Meta.Parameters[method.Def.ParameterStart + method.Def.ParameterCount - 1].TypeIndex);

    private bool HasIndexer(int typeDef)
    {
        var definition = _p.Meta.Types[typeDef];
        for (int i = 0; i < definition.PropertyCount; i++)
        {
            int propertyIndex = definition.PropertyStart + i;
            if (propertyIndex < 0 || propertyIndex >= _p.Meta.Properties.Length) break;
            var property = _p.Meta.Properties[propertyIndex];
            if (property.Get >= 0 && MethodAt(definition.MethodStart + property.Get) is { Def.ParameterCount: > 0 }) return true;
            if (property.Get < 0 && property.Set >= 0 && MethodAt(definition.MethodStart + property.Set) is { Def.ParameterCount: > 1 }) return true;
        }
        return false;
    }

    private bool IsWrittenExtension(TypeInfo typeInfo, MethodInfo method) =>
        CompileSafe && method.IsStatic && method.Def.ParameterCount > 0 && typeInfo.IsAbstract && typeInfo.IsSealed && typeInfo.DeclaringIndex < 0 && typeInfo.Def.GenericContainerIndex < 0
        && Decompiler.ExtensionMethods.HasAttribute(_attributes.Describe(method.Def.Token, typeInfo.ImageIndex));

    private void EmitMethod(int typeDef, MethodInfo method)
    {
        var definition = method.Def;
        var typeInfo = _p.Types[typeDef];
        bool isInterface = typeInfo.IsInterface;
        if (_o.Annotations) WriteOffsets(method);
        EmitAttributes(definition.Token, typeDef, new AttributeTarget(method.Name, IsMethod: true, IsStatic: method.IsStatic, InGeneratedType: IsGenerated(typeDef), InStaticClass: typeInfo.IsAbstract && typeInfo.IsSealed));
        EmitCallAnalysis(method);
        _sb.AnchorMethod(method.Index);
        var import = _o.BodyWriter is not null ? PinvokeImports.Find(_p, method) : null;
        if (import is { } dllImport) _sb.Line("[" + (CompileSafe ? "global::System.Runtime.InteropServices." : "") + "DllImport(\"" + Constants.EscapeString(dllImport.Module) + "\", EntryPoint = \"" + Constants.EscapeString(dllImport.EntryPoint) + "\")]");

        string mods = MethodModifiers(method, typeDef, forProperty: false) + (import is not null && (definition.IFlags & 0x1000) == 0 ? "extern " : "");
        bool isCtor = method.Name == ".ctor", isCctor = method.Name == ".cctor";
        bool isFinalizer = method.Name == "Finalize" && definition.ParameterCount == 0 && !isInterface;
        if (isCctor) _sb.Write("static ");
        else _sb.Write(mods);

        if (isCtor || isCctor) _sb.Ref(Identifier(_p.Names.OverrideType(typeDef) ?? _p.Types[typeDef].Name), RefKind.Method, method.Index);
        else if (isFinalizer) _sb.Ref("~" + Identifier(_p.Names.OverrideType(typeDef) ?? _p.Types[typeDef].Name), RefKind.Method, method.Index);
        else
        {
            WriteType(_p.TypeTable.Get(definition.ReturnType));
            _sb.Write(" ");
            _sb.Ref(Identifier(_p.Names.Method(method.Index)), RefKind.Method, method.Index);
            var genericParameters = _p.MethodGenericParams(method);
            if (genericParameters.Count > 0) _sb.Write("<" + string.Join(", ", genericParameters.Select(Identifier)) + ">");
        }
        _sb.Write("(");
        if (IsWrittenExtension(typeInfo, method)) _sb.Write("this ");
        WriteParameters(method);
        _sb.Write(")");
        WriteMethodConstraints(method);

        bool isExtern = (definition.IFlags & 0x1000) != 0 || import is not null;
        if (_o.BodyWriter is { } bodyWriter && !method.IsAbstract && !isExtern && !(isInterface && !method.IsStatic))
        {
            _sb.Line();
            if (bodyWriter(method, _sb, this)) return;
            if (_o.CompileSafe) EmitUnsupportedBody("no native method body is available for this method");
            else _sb.Line("{ }");
            return;
        }

        var body = _o.BodyProvider?.Invoke(method);
        if (method.IsAbstract || isExtern || isInterface && !method.IsStatic && body is null)
        {
            _sb.Line(";");
            return;
        }
        if (body is null)
        {
            _sb.Line(" { }");
            return;
        }
        _sb.Line();
        _sb.Line("{");
        _sb.Indent();
        foreach (var line in body) _sb.Line(line);
        _sb.Unindent();
        _sb.Line("}");
    }

    private void EmitCallAnalysis(MethodInfo method)
    {
        if (_o.CallAnalysis?.GetValueOrDefault(method.Index) is not { } calls) return;
        if (calls.DeduplicatedMethod) _sb.Line("[DeduplicatedMethod]");
        _sb.Line($"[CallerCount(Count = {calls.CallerCount})]");
        foreach (int calledMethod in calls.Calls) EmitCalls(_p.Methods[calledMethod]);
        if (calls.CallsDeduplicatedMethods > 0) _sb.Line($"[CallsDeduplicatedMethods(Count = {calls.CallsDeduplicatedMethods})]");
        if (calls.CallsUnknownMethods > 0) _sb.Line($"[CallsUnknownMethods(Count = {calls.CallsUnknownMethods})]");
    }

    private void EmitCalls(MethodInfo target)
    {
        var declaringType = new TypeRef { Code = _p.Types[target.TypeIndex].IsValueType ? Et.ValueType : Et.Class, TypeDef = target.TypeIndex };
        _sb.Write("[Calls(Type = ");
        WriteTypeValue(declaringType);
        _sb.Write($", Member = \"{_p.Names.Method(target.Index)}\"");
        var genericParameters = _p.MethodGenericParams(target);
        if (genericParameters.Count > 0) _sb.Write($", MemberTypeParameters = new object[] {{ {string.Join(", ", genericParameters.Select(name => $"\"{name}\""))} }}");
        if (target.Def.ParameterCount > 0)
        {
            _sb.Write(", MemberParameters = new object[] { ");
            for (int i = 0; i < target.Def.ParameterCount; i++)
            {
                int parameterIndex = target.Def.ParameterStart + i;
                if (parameterIndex < 0 || parameterIndex >= _p.Meta.Parameters.Length) break;
                if (i > 0) _sb.Write(", ");
                WriteTypeValue(_p.TypeTable.Get(_p.Meta.Parameters[parameterIndex].TypeIndex));
            }
            _sb.Write(" }");
        }
        _sb.Write(", ReturnType = ");
        WriteTypeValue(_p.TypeTable.Get(target.Def.ReturnType));
        _sb.Line(")]");
    }

    private void WriteTypeValue(TypeRef type)
    {
        if (type.HasAnyGenericParameters)
        {
            _sb.Write($"\"{_p.TypeTable.Name(type, full: true)}\"");
            return;
        }
        _sb.Write("typeof(");
        WriteType(type, ignoreByRef: true);
        _sb.Write(type.ByRef ? "&)" : ")");
    }

    private void EmitUnsupportedBody(string reason)
    {
        _sb.Line("{");
        _sb.Indent();
        _sb.Line("throw new global::System.NotSupportedException(\"" + Constants.EscapeString(reason) + "\");");
        _sb.Unindent();
        _sb.Line("}");
    }

    private void WriteOffsets(MethodInfo method)
    {
        if (method.Address != 0)
        {
            ulong rva = method.Address - _p.Image.BaseAddr;
            _sb.Line($"// RVA: 0x{rva:X}  VA: 0x{method.Address:X}  Token: 0x{method.Def.Token:X8}  Slot: {(method.Def.Slot == 0xFFFF ? "-" : method.Def.Slot.ToString(CultureInfo.InvariantCulture))}");
            if (_addressCounts.GetValueOrDefault(method.Address) is > 1 and var shared) _sb.Line($"// shares its address with {shared - 1} other methods");
        }
        else _sb.Line($"// RVA: -1  Token: 0x{method.Def.Token:X8}");
    }

    private static string MethodAccess(ushort flags) => (flags & 7) switch
    {
        1 => "private ",
        2 => "private protected ",
        3 => "internal ",
        4 => "protected ",
        5 => "protected internal ",
        6 => "public ",
        _ => "",
    };

    private string MethodModifiers(MethodInfo method, int typeDef, bool forProperty)
    {
        var typeInfo = _p.Types[typeDef];
        ushort flags = method.Def.Flags;
        if (typeInfo.IsInterface) return (flags & 0x10) != 0 ? "static " : "";
        var builder = new StringBuilder(MethodAccess(flags));
        if (method.Name.Contains('.') && method.Name != ".ctor" && method.Name != ".cctor") builder.Clear();
        bool isStatic = (flags & 0x10) != 0, isVirtual = (flags & 0x40) != 0, isAbstract = (flags & 0x400) != 0, newSlot = (flags & 0x100) != 0, isFinal = (flags & 0x20) != 0;
        if (isStatic && method.Name != ".cctor") builder.Append("static ");
        else if (isAbstract) builder.Append("abstract ");
        else if (isVirtual)
        {
            if (isFinal && !newSlot) builder.Append("sealed override ");
            else if (!newSlot) builder.Append("override ");
            else if (!isFinal) builder.Append("virtual ");
        }
        if ((method.Def.IFlags & 0x1000) != 0 && !forProperty) builder.Append("extern ");
        return builder.ToString();
    }

    private void WriteParameters(MethodInfo method, bool skipLast = false)
    {
        int count = method.Def.ParameterCount - (skipLast ? 1 : 0);
        var renames = _o.ParameterRenames?.Invoke(method.Index);
        for (int i = 0; i < count; i++)
        {
            int parameterIndex = method.Def.ParameterStart + i;
            if (parameterIndex < 0 || parameterIndex >= _p.Meta.Parameters.Length) break;
            var parameter = _p.Meta.Parameters[parameterIndex];
            var type = _p.TypeTable.Get(parameter.TypeIndex);
            ushort attrs = _p.ParamAttrs(parameterIndex);
            if (i > 0) _sb.Write(", ");
            if (type.ByRef) _sb.Write((attrs & 2) != 0 && (attrs & 1) == 0 ? "out " : (attrs & 1) != 0 && (attrs & 2) == 0 ? "in " : "ref ");
            WriteType(type, ignoreByRef: true);
            string original = _p.Names.Param(parameterIndex, i);
            string shown = renames is not null && renames.TryGetValue(original, out var renamed) ? renamed : original;
            _sb.Write(" ");
            _sb.Ref(SafeIdentifier(shown), RefKind.Variable, method.Index, original);
            if (_consts.TryParamDefault(parameterIndex, out var defaultValue) && (attrs & 0x1000) != 0)
                _sb.Write(" = " + _consts.Format(type, _consts.Read(type, defaultValue.DataIndex)));
        }
    }

    private string SafeIdentifier(string name) => name.Length == 0 ? "_" : Identifier(name);

    private string Identifier(string name) => CSharpIdentifier.Written(name, CompileSafe);

    private void WriteConstraints(int typeDef)
    {
        foreach (var level in _p.TypeTable.Chain(typeDef).Skip(0).TakeLast(1))
            for (int k = 0; k < level.OwnCount; k++) WriteConstraint(level.ParamStart + k);
    }

    private void WriteMethodConstraints(MethodInfo method)
    {
        if (method.Def.GenericContainerIndex < 0 || method.Def.GenericContainerIndex >= _p.Meta.GenericContainers.Length) return;
        var container = _p.Meta.GenericContainers[method.Def.GenericContainerIndex];
        for (int i = 0; i < container.TypeArgc; i++) WriteConstraint(container.GenericParameterStart + i);
    }

    private void WriteConstraint(int parameterIndex)
    {
        if (parameterIndex < 0 || parameterIndex >= _p.Meta.GenericParams.Length) return;
        var genericParameter = _p.Meta.GenericParams[parameterIndex];
        var parts = new List<Action>();
        if ((genericParameter.Flags & 4) != 0) parts.Add(() => _sb.Write("class"));
        if ((genericParameter.Flags & 8) != 0) parts.Add(() => _sb.Write("struct"));
        for (int i = 0; i < genericParameter.ConstraintsCount; i++)
        {
            int constraintIndex = genericParameter.ConstraintsStart + i;
            if (constraintIndex < 0 || constraintIndex >= _p.Meta.GenericConstraints.Length) continue;
            var constraintType = _p.TypeTable.Get(_p.Meta.GenericConstraints[constraintIndex]);
            if (IsSystem(constraintType, "ValueType") && (genericParameter.Flags & 8) != 0) continue;
            parts.Add(() => WriteType(constraintType));
        }
        if ((genericParameter.Flags & 0x10) != 0 && (genericParameter.Flags & 8) == 0) parts.Add(() => _sb.Write("new()"));
        if (parts.Count == 0) return;
        _sb.Write(" where " + Identifier(_p.Meta.GetString(genericParameter.NameIndex)) + " : ");
        for (int i = 0; i < parts.Count; i++) { if (i > 0) _sb.Write(", "); parts[i](); }
    }

    private string DisplayNameWithParams(int typeDef)
    {
        var chain = _p.TypeTable.Chain(typeDef);
        var last = chain[^1];
        var builder = new StringBuilder(Identifier(last.Name));
        if (last.OwnCount > 0)
        {
            builder.Append('<');
            for (int k = 0; k < last.OwnCount; k++)
            {
                if (k > 0) builder.Append(", ");
                int parameterIndex = last.ParamStart + k;
                string parameterName = parameterIndex >= 0 && parameterIndex < _p.Meta.GenericParams.Length ? Identifier(_p.Meta.GetString(_p.Meta.GenericParams[parameterIndex].NameIndex)) : "T";
                int flags = parameterIndex >= 0 && parameterIndex < _p.Meta.GenericParams.Length ? _p.Meta.GenericParams[parameterIndex].Flags : 0;
                builder.Append((flags & 3) == 1 ? "out " : (flags & 3) == 2 ? "in " : "").Append(parameterName);
            }
            builder.Append('>');
        }
        return builder.ToString();
    }

    private string Kind(TypeInfo typeInfo, out bool isDelegate)
    {
        isDelegate = false;
        if (typeInfo.IsInterface) return "interface";
        if (typeInfo.IsEnum) return "enum";
        if (typeInfo.IsValueType) return "struct";
        if (typeInfo.Def.ParentIndex >= 0 && IsSystem(_p.TypeTable.Get(typeInfo.Def.ParentIndex), "MulticastDelegate")) { isDelegate = true; return "delegate"; }
        return "class";
    }

    private string TypeModifiers(TypeInfo typeInfo, string kind)
    {
        uint flags = typeInfo.Def.Flags;
        var builder = new StringBuilder((flags & 7) switch
        {
            1 or 2 => "public ",
            3 => "private ",
            4 => "protected ",
            5 => "internal ",
            6 => "private protected ",
            7 => "protected internal ",
            _ => "internal ",
        });
        if (kind == "class")
        {
            bool isAbstract = (flags & 0x80) != 0, isSealed = (flags & 0x100) != 0;
            if (isAbstract && isSealed) builder.Append("static ");
            else if (isAbstract) builder.Append("abstract ");
            else if (isSealed) builder.Append("sealed ");
        }
        else if (kind == "delegate") builder.Append("sealed ");
        return builder.ToString();
    }

    private bool IsSystem(TypeRef type, string name) =>
        type.TypeDef >= 0 && type.TypeDef < _p.Types.Length && _p.Types[type.TypeDef].Namespace == "System" && _p.Types[type.TypeDef].Name == name;

    private void WriteType(TypeRef type, bool ignoreByRef = false)
    {
        if (type.ByRef && !ignoreByRef) _sb.Write("ref ");
        switch (type.Code)
        {
            case Et.Class or Et.ValueType:
                if (type.TypeDef < 0 || type.TypeDef >= _p.Types.Length) { _sb.Write("?"); return; }
                if (TryKeyword(type.TypeDef) is { } kw) { _sb.Write(kw); return; }
                WriteTypeName(type.TypeDef, Array.Empty<TypeRef>());
                return;
            case Et.GenericInst:
                if (type.TypeDef < 0 || type.TypeDef >= _p.Types.Length) { _sb.Write("?"); return; }
                if (IsNullable(type.TypeDef) && type.Args.Length == 1) { WriteType(type.Args[0]); _sb.Write("?"); return; }
                WriteTypeName(type.TypeDef, type.Args);
                return;
            case Et.SzArray: WriteType(type.Element!); _sb.Write("[]"); return;
            case Et.Array: WriteType(type.Element!); _sb.Write("[" + new string(',', type.Rank - 1) + "]"); return;
            case Et.Ptr: WriteType(type.Element!); _sb.Write("*"); return;
            case Et.Var or Et.MVar: _sb.Write(Identifier(_p.TypeTable.BareName(type))); return;
            case Et.I: _sb.Write("nint"); return;
            case Et.U: _sb.Write("nuint"); return;
            default: _sb.Write(_p.TypeTable.BareName(type)); return;
        }
    }

    private bool IsNullable(int typeDef) => _p.Types[typeDef].Namespace == "System" && _p.Types[typeDef].Name == "Nullable";

    private string? TryKeyword(int typeDef)
    {
        var typeInfo = _p.Types[typeDef];
        if (typeInfo.Namespace != "System") return null;
        return typeInfo.Name switch
        {
            "Object" => "object",
            "String" => "string",
            "Boolean" => "bool",
            "Byte" => "byte",
            "SByte" => "sbyte",
            "Int16" => "short",
            "UInt16" => "ushort",
            "Int32" => "int",
            "UInt32" => "uint",
            "Int64" => "long",
            "UInt64" => "ulong",
            "Single" => "float",
            "Double" => "double",
            "Char" => "char",
            "Void" => "void",
            "Decimal" => "decimal",
            "IntPtr" => "nint",
            "UIntPtr" => "nuint",
            _ => null,
        };
    }

    private void WriteTypeName(int typeDef, TypeRef[] args)
    {
        var chain = _p.TypeTable.Chain(typeDef);
        string rootNs = _p.Types[chain[0].TypeDef].Namespace;
        string simple = chain[0].Name;
        string key = simple + "`" + chain[0].OwnCount;

        string prefix = "";
        if (_collect)
        {
            if (!_simpleNames.TryGetValue(key, out var names)) _simpleNames[key] = names = new HashSet<string>();
            names.Add(rootNs);
            _usings.Add(rootNs);
        }
        else if (_qualify.Contains(key) && rootNs.Length > 0) prefix = CSharpIdentifier.Qualified(rootNs, CompileSafe) + ".";

        if (prefix.Length > 0) _sb.Write(prefix);
        for (int i = 0; i < chain.Count; i++)
        {
            if (i > 0) _sb.Write(".");
            _sb.Ref(Identifier(chain[i].Name), RefKind.Type, chain[i].TypeDef);
            if (chain[i].OwnCount > 0)
            {
                _sb.Write("<");
                int used = args.Length == 0 ? 0 : chain.Take(i).Sum(c => c.OwnCount);
                for (int k = 0; k < chain[i].OwnCount; k++)
                {
                    if (k > 0) _sb.Write(", ");
                    if (args.Length > 0 && used + k < args.Length) WriteType(args[used + k]);
                    else
                    {
                        int parameterIndex = chain[i].ParamStart + k;
                        _sb.Write(parameterIndex >= 0 && parameterIndex < _p.Meta.GenericParams.Length ? Identifier(_p.Meta.GetString(_p.Meta.GenericParams[parameterIndex].NameIndex)) : "T");
                    }
                }
                _sb.Write(">");
            }
        }
    }

    private sealed class UsingComparer : IComparer<string>
    {
        public static readonly UsingComparer Instance = new();
        public int Compare(string? first, string? second)
        {
            bool firstIsSystem = first!.StartsWith("System", StringComparison.Ordinal), secondIsSystem = second!.StartsWith("System", StringComparison.Ordinal);
            return firstIsSystem != secondIsSystem ? (firstIsSystem ? -1 : 1) : string.CompareOrdinal(first, second);
        }
    }
}
