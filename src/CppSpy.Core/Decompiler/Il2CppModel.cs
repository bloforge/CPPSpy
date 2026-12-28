using System.Collections.Concurrent;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public sealed class FieldSlot
{
    public required int FieldIndex { get; init; }
    public required int Owner { get; init; }
    public required string Name { get; init; }
    public required TypeRef Type { get; init; }
    public int Offset { get; init; }
    public int Size { get; set; }
    public bool IsStatic { get; init; }
    public bool IsFloat { get; init; }
}

public sealed class TypeLayout
{
    public int TypeDef { get; init; }
    public bool IsValueType { get; init; }
    public bool IsEnum { get; init; }
    public int Size { get; set; }
    public int Align { get; set; } = 1;
    public List<FieldSlot> Instance { get; } = new();
    public List<FieldSlot> Statics { get; } = new();
    public bool SizeKnown { get; set; } = true;

    public int HfaCount { get; set; }
    public bool HfaDouble { get; set; }
    public bool IsHfa => HfaCount > 0;

    public FieldSlot? InstanceAt(int offset)
    {
        FieldSlot? best = null;
        foreach (var field in Instance)
            if (field.Offset == offset && (best is null || true)) best = field;
        return best;
    }

    public FieldSlot? InstanceCovering(int offset)
    {
        FieldSlot? best = null;
        foreach (var field in Instance)
            if (offset >= field.Offset && offset < field.Offset + Math.Max(field.Size, 1)) best = field;
        return best;
    }

    public FieldSlot? StaticAt(int offset)
    {
        foreach (var field in Statics)
            if (field.Offset == offset) return field;
        return null;
    }

    public FieldSlot? StaticCovering(int offset)
    {
        foreach (var field in Statics)
            if (offset >= field.Offset && offset < field.Offset + Math.Max(field.Size, 1)) return field;
        return null;
    }
}

public sealed class MethodSig
{
    public required int MethodIndex { get; init; }
    public required string Name { get; init; }
    public required int DeclaringType { get; init; }
    public required bool IsStatic { get; init; }
    public required TypeRef Return { get; init; }
    public required ParamSig[] Params { get; init; }
    public bool IsCtor => Name == ".ctor";
}

public sealed record ParamSig(string Name, TypeRef Type, bool ByRef, bool IsOut);

public abstract record ArgLoc;
public sealed record IntRegLoc(int Reg) : ArgLoc;
public sealed record FloatRegLoc(int Reg) : ArgLoc;
public sealed record HfaLoc(int FirstReg, int Count, bool IsDouble) : ArgLoc;
public sealed record IntPairLoc(int FirstReg, int Count) : ArgLoc;
public sealed record StackLoc(int Offset) : ArgLoc;

public sealed record IndirectLoc(int Reg) : ArgLoc;

public sealed record ArgSlot(string Name, TypeRef Type, ArgLoc Loc, bool IsThis = false);

public sealed class Il2CppModel
{
    public Il2CppProgram P { get; }
    private readonly ConcurrentDictionary<int, TypeLayout> _layouts = new();
    private readonly ConcurrentDictionary<int, MethodSig> _sigs = new();
    private readonly ConcurrentDictionary<int, int[]> _ancestors = new();
    private readonly ConcurrentDictionary<int, bool> _extensionMethods = new();
    private readonly Lazy<CustomAttributeAnalyzer> _attributes;
    private readonly Lazy<Dictionary<int, ulong>> _sharedCode;

    public Il2CppModel(Il2CppProgram program)
    {
        P = program;
        _attributes = new Lazy<CustomAttributeAnalyzer>(() => new CustomAttributeAnalyzer(program, new Constants(program)));
        _sharedCode = new Lazy<Dictionary<int, ulong>>(() => SharedCode(program.GenericMethods));
    }

    public bool IsExtensionMethod(int methodIndex) => _extensionMethods.GetOrAdd(methodIndex, index =>
        ExtensionMethods.HasAttribute(_attributes.Value.Describe(P.Methods[index].Def.Token, P.Types[P.Methods[index].TypeIndex].ImageIndex)));

    private CsType? _stringCs;

    public CsType StringCs => _stringCs ??= ToCs(new TypeRef { Code = Et.String, TypeDef = P.TypeTable.StringDef });

    public int ParentOf(int typeDef)
    {
        if (typeDef < 0 || typeDef >= P.Types.Length) return -1;
        int parentIndex = P.Types[typeDef].Def.ParentIndex;
        if (parentIndex < 0) return -1;
        var parentType = P.TypeTable.Get(parentIndex);
        return parentType.TypeDef;
    }

    public int[] Ancestors(int typeDef) => _ancestors.GetOrAdd(typeDef, startDef =>
    {
        var list = new List<int>();
        for (int cur = startDef, guard = 0; cur >= 0 && guard < 64; cur = ParentOf(cur), guard++) list.Add(cur);
        return list.ToArray();
    });

    public bool IsSubclassOf(int typeDef, int baseDef) => typeDef >= 0 && Ancestors(typeDef).Contains(baseDef);

    public string FullName(int typeDef) => P.Index.TypeFullName(typeDef);

    public ulong SharedCodeAddress(int methodIndex) => _sharedCode.Value.GetValueOrDefault(methodIndex);

    internal static Dictionary<int, ulong> SharedCode(IEnumerable<GenericMethodInfo> instances)
    {
        var shared = new Dictionary<int, ulong>();
        foreach (var instance in instances)
        {
            if (instance.Address == 0 || instance.ClassArgs.Length + instance.MethodArgs.Length == 0) continue;
            if (!instance.ClassArgs.All(IsSharedReference) || !instance.MethodArgs.All(IsSharedReference)) continue;
            shared.TryAdd(instance.MethodDefIndex, instance.Address);
        }
        return shared;
    }

    private static bool IsSharedReference(TypeRef typeRef) => typeRef is { Code: Et.Object, ByRef: false };

    public bool IsSystemType(int typeDef, string name) =>
        typeDef >= 0 && typeDef < P.Types.Length && P.Types[typeDef].Namespace == "System" && P.Types[typeDef].Name == name;

    public int SizeOf(TypeRef typeRef, out int align, out bool known)
    {
        known = true;
        align = 1;
        if (typeRef.ByRef) { align = 8; return 8; }
        switch (typeRef.Code)
        {
            case Et.Void: return 0;
            case Et.Boolean or Et.I1 or Et.U1: return 1;
            case Et.Char or Et.I2 or Et.U2: align = 2; return 2;
            case Et.I4 or Et.U4 or Et.R4: align = 4; return 4;
            case Et.I8 or Et.U8 or Et.R8 or Et.I or Et.U: align = 8; return 8;
            case Et.ValueType or Et.GenericInst when typeRef.IsValueType && typeRef.TypeDef >= 0:
                {
                    var layout = Layout(typeRef);
                    align = layout.Align;
                    known = layout.SizeKnown && !HasOpenArgs(typeRef);
                    return layout.Size;
                }
            default: align = 8; return 8;
        }
    }

    public bool IsGenericDef(int typeDef) => typeDef >= 0 && typeDef < P.Meta.Types.Length && P.Meta.Types[typeDef].GenericContainerIndex >= 0;

    public static bool IsOpen(TypeRef typeRef) => HasOpenArgs(typeRef);

    private static bool HasOpenArgs(TypeRef typeRef)
    {
        if (typeRef.Code is Et.Var or Et.MVar) return true;
        foreach (var argument in typeRef.Args) if (HasOpenArgs(argument)) return true;
        return typeRef.Element is { } elementType && HasOpenArgs(elementType);
    }

    private readonly ConcurrentDictionary<TypeRef, TypeLayout> _byRef = new(ReferenceEqualityComparer.Instance);
    private readonly ConcurrentDictionary<string, TypeLayout> _instLayouts = new();
    [ThreadStatic] private static HashSet<string>? _genericBusy;

    public TypeLayout Layout(TypeRef typeRef)
    {
        if (typeRef.TypeDef < 0) return Layout(0);
        if (!IsGenericDef(typeRef.TypeDef)) return Layout(typeRef.TypeDef);
        if (_byRef.TryGetValue(typeRef, out var hit)) return hit;
        string key = typeRef.TypeDef + "<" + string.Join(",", typeRef.Args.Select(a => P.TypeTable.Name(a))) + ">";
        var layout = _instLayouts.GetOrAdd(key, _ => BuildGenericLayout(typeRef.TypeDef, typeRef.Args, key));
        _byRef.TryAdd(typeRef, layout);
        return layout;
    }

    private static int AlignUp(int value, int align) => align <= 1 ? value : (value + align - 1) / align * align;

    private TypeLayout BuildGenericLayout(int typeDef, TypeRef[] args, string key)
    {
        var info = P.Types[typeDef];
        var layout = new TypeLayout { TypeDef = typeDef, IsValueType = info.IsValueType, IsEnum = info.IsEnum };
        var busy = _genericBusy ??= new HashSet<string>();
        if (!busy.Add(key)) { layout.SizeKnown = false; layout.Size = 8; layout.Align = 8; return layout; }
        try
        {
            int cur = 0, maxAlign = 1;
            if (!info.IsValueType)
            {
                maxAlign = 8;
                cur = 0x10;
                if (info.Def.ParentIndex >= 0)
                {
                    var parentType = P.TypeTable.Get(info.Def.ParentIndex);
                    if (parentType.TypeDef >= 0 && parentType.TypeDef != typeDef)
                    {
                        var parentLayout = Layout(Subst(parentType, args, Array.Empty<TypeRef>()));
                        layout.Instance.AddRange(parentLayout.Instance);
                        cur = AlignUp(parentLayout.Size, 8);
                        if (!parentLayout.SizeKnown) layout.SizeKnown = false;
                    }
                }
            }
            int staticCur = 0;
            var typeDefinition = P.Meta.Types[typeDef];
            for (int i = 0; i < typeDefinition.FieldCount; i++)
            {
                int fieldIndex = typeDefinition.FieldStart + i;
                if (fieldIndex < 0 || fieldIndex >= P.Meta.Fields.Length) break;
                var fieldDef = P.Meta.Fields[fieldIndex];
                ushort attributes = P.FieldAttributes(fieldIndex);
                if ((attributes & 0x40) != 0) continue;
                bool isStatic = (attributes & 0x10) != 0;
                var type = Subst(P.TypeTable.Get(fieldDef.TypeIndex), args, Array.Empty<TypeRef>());
                int size = SizeOf(type, out int alignment, out bool known);
                if (!known) layout.SizeKnown = false;
                int offset;
                if (isStatic) { offset = AlignUp(staticCur, alignment); staticCur = offset + size; }
                else { offset = AlignUp(cur, alignment); cur = offset + size; maxAlign = Math.Max(maxAlign, alignment); }
                var slot = new FieldSlot
                {
                    FieldIndex = fieldIndex,
                    Owner = typeDef,
                    Name = P.Meta.GetString(fieldDef.NameIndex),
                    Type = type,
                    Offset = offset,
                    Size = size,
                    IsStatic = isStatic,
                    IsFloat = type.Code is Et.R4 or Et.R8,
                };
                (isStatic ? layout.Statics : layout.Instance).Add(slot);
            }
            layout.Instance.Sort((a, b) => a.Offset.CompareTo(b.Offset));
            layout.Align = maxAlign;
            layout.Size = info.IsValueType ? (layout.Instance.Count == 0 ? 1 : AlignUp(cur, maxAlign)) : Math.Max(cur, 0x10);
            if (args.Length == 0 || HasOpenArgs(new TypeRef { Code = Et.GenericInst, TypeDef = typeDef, Args = args })) layout.SizeKnown = false;
            return layout;
        }
        finally { busy.Remove(key); }
    }

    public TypeLayout Layout(int typeDef)
    {
        if (_layouts.TryGetValue(typeDef, out var hit)) return hit;
        var built = IsGenericDef(typeDef) ? BuildGenericLayout(typeDef, Array.Empty<TypeRef>(), typeDef + "<>") : BuildLayout(typeDef, new HashSet<int>());
        var layout = _layouts.GetOrAdd(typeDef, built);
        FinishStatics(layout);
        return layout;
    }

    private void FinishStatics(TypeLayout layout)
    {
        foreach (var staticField in layout.Statics)
            if (staticField.Size < 0) staticField.Size = SizeOf(staticField.Type, out _, out _);
    }

    private TypeLayout BuildLayout(int typeDef, HashSet<int> busy)
    {
        var info = P.Types[typeDef];
        var layout = new TypeLayout { TypeDef = typeDef, IsValueType = info.IsValueType, IsEnum = info.IsEnum };
        if (!busy.Add(typeDef)) { layout.SizeKnown = false; layout.Size = 8; layout.Align = 8; return layout; }

        int parent = ParentOf(typeDef);
        if (parent >= 0 && !info.IsValueType)
        {
            var parentLayout = Layout(parent);
            layout.Instance.AddRange(parentLayout.Instance);
            layout.Statics.AddRange(parentLayout.Statics.Where(_ => false));
        }

        int maxEnd = 0, maxAlign = 1;
        var typeDefinition = P.Meta.Types[typeDef];
        for (int i = 0; i < typeDefinition.FieldCount; i++)
        {
            int fieldIndex = typeDefinition.FieldStart + i;
            if (fieldIndex < 0 || fieldIndex >= P.Meta.Fields.Length) break;
            var fieldDef = P.Meta.Fields[fieldIndex];
            var type = P.TypeTable.Get(fieldDef.TypeIndex);
            ushort attributes = P.FieldAttributes(fieldIndex);
            bool isStatic = (attributes & 0x10) != 0, isLiteral = (attributes & 0x40) != 0;
            if (isLiteral) continue;
            int offset = P.FieldOffset(typeDef, i);

            if (info.IsValueType && !isStatic && offset >= 0x10) offset -= 0x10;
            int alignment = 1;
            bool known = true;
            int size = -1;
            if (!isStatic) size = SizeOfNested(type, busy, out alignment, out known);
            if (!known) layout.SizeKnown = false;
            var slot = new FieldSlot
            {
                FieldIndex = fieldIndex,
                Owner = typeDef,
                Name = P.Meta.GetString(fieldDef.NameIndex),
                Type = type,
                Offset = offset,
                Size = size,
                IsStatic = isStatic,
                IsFloat = type.Code is Et.R4 or Et.R8,
            };
            if (isStatic) { layout.Statics.Add(slot); continue; }
            layout.Instance.Add(slot);
            if (offset >= 0)
            {
                maxEnd = Math.Max(maxEnd, offset + size);
                maxAlign = Math.Max(maxAlign, alignment);
            }
        }
        layout.Instance.Sort((a, b) => a.Offset.CompareTo(b.Offset));

        if (info.IsValueType)
        {
            layout.Align = maxAlign;
            layout.Size = layout.Instance.Count == 0 ? 1 : (maxEnd + maxAlign - 1) / maxAlign * maxAlign;
            ClassifyHfa(layout);
        }
        else
        {
            layout.Align = 8;
            layout.Size = Math.Max(maxEnd, 0x10);
        }
        busy.Remove(typeDef);
        return layout;
    }

    private int SizeOfNested(TypeRef typeRef, HashSet<int> busy, out int align, out bool known)
    {
        known = true;
        align = 1;
        if (typeRef.ByRef) { align = 8; return 8; }
        if ((typeRef.Code == Et.ValueType || typeRef.Code == Et.GenericInst) && typeRef.IsValueType && typeRef.TypeDef >= 0)
        {
            if (IsGenericDef(typeRef.TypeDef)) { var genericLayout = Layout(typeRef); align = genericLayout.Align; known = genericLayout.SizeKnown && !HasOpenArgs(typeRef); return genericLayout.Size; }
            if (_layouts.TryGetValue(typeRef.TypeDef, out var done)) { align = done.Align; known = done.SizeKnown && typeRef.Args.Length == 0; return done.Size; }
            if (busy.Contains(typeRef.TypeDef)) { known = false; align = 8; return 8; }
            var layout = BuildLayout(typeRef.TypeDef, busy);
            if (_layouts.TryAdd(typeRef.TypeDef, layout)) FinishStatics(layout);
            else layout = _layouts[typeRef.TypeDef];
            align = layout.Align;
            known = layout.SizeKnown && typeRef.Args.Length == 0;
            return layout.Size;
        }
        return SizeOf(typeRef, out align, out known);
    }

    private void ClassifyHfa(TypeLayout layout)
    {
        var flat = new List<(int Offset, bool Dbl)>();
        bool ok = Flatten(layout.TypeDef, 0, flat, 0);
        if (!ok || flat.Count is < 1 or > 4) return;
        bool isDouble = flat[0].Dbl;
        if (flat.Any(f => f.Dbl != isDouble)) return;
        layout.HfaCount = flat.Count;
        layout.HfaDouble = isDouble;
    }

    private bool Flatten(int typeDef, int baseOffset, List<(int, bool)> flat, int depth)
    {
        if (depth > 4) return false;
        var layout = _layouts.TryGetValue(typeDef, out var cachedLayout) ? cachedLayout : null;

        var typeDefinition = P.Meta.Types[typeDef];
        for (int i = 0; i < typeDefinition.FieldCount; i++)
        {
            int fieldIndex = typeDefinition.FieldStart + i;
            ushort attributes = P.FieldAttributes(fieldIndex);
            if ((attributes & 0x50) != 0) continue;
            var type = P.TypeTable.Get(P.Meta.Fields[fieldIndex].TypeIndex);
            int offset = baseOffset + Math.Max(P.FieldOffset(typeDef, i), 0);
            switch (type.Code)
            {
                case Et.R4: flat.Add((offset, false)); break;
                case Et.R8: flat.Add((offset, true)); break;
                case Et.ValueType when type.TypeDef >= 0 && !P.Types[type.TypeDef].IsEnum:
                    if (!Flatten(type.TypeDef, offset, flat, depth + 1)) return false;
                    break;
                default: return false;
            }
        }
        _ = layout;
        return true;
    }

    public CsType ToCs(TypeRef typeRef)
    {
        if (typeRef.ByRef) return new CsType(CsKind.Pointer, "ref", 64, false, typeRef);
        return typeRef.Code switch
        {
            Et.Void => CsType.Void,
            Et.Boolean => CsType.Bool,
            Et.I1 => CsType.Int8,
            Et.U1 => CsType.UInt8,
            Et.I2 => CsType.Int16,
            Et.U2 => CsType.UInt16,
            Et.Char => CsType.Char,
            Et.I4 => CsType.Int32,
            Et.U4 => CsType.UInt32,
            Et.I8 => CsType.Int64,
            Et.U8 => CsType.UInt64,
            Et.R4 => CsType.Single,
            Et.R8 => CsType.Double,
            Et.I => CsType.IntPtr,
            Et.U => new CsType(CsKind.Int, "UIntPtr", 64, false),
            Et.String => new CsType(CsKind.Ref, "string", 64, false, typeRef),
            Et.Object => new CsType(CsKind.Ref, "object", 64, false, typeRef),
            Et.ValueType or Et.GenericInst when typeRef.IsValueType =>
                P.Types[Math.Max(typeRef.TypeDef, 0)].IsEnum
                    ? new CsType(CsKind.Int, P.TypeTable.BareName(typeRef), EnumBits(typeRef.TypeDef), EnumSigned(typeRef.TypeDef), typeRef)
                    : new CsType(CsKind.Struct, P.TypeTable.BareName(typeRef), Layout(typeRef.TypeDef).Size * 8, true, typeRef),
            Et.Class or Et.GenericInst or Et.SzArray or Et.Array => new CsType(CsKind.Ref, P.TypeTable.BareName(typeRef), 64, false, typeRef),
            Et.Ptr or Et.FnPtr => new CsType(CsKind.Pointer, "void*", 64, false, typeRef),
            _ => CsType.Unknown,
        };
    }

    private int EnumBits(int typeDef) => Layout(typeDef).Instance.FirstOrDefault(f => !f.IsStatic)?.Size * 8 ?? 32;
    private bool EnumSigned(int typeDef) => (Layout(typeDef).Instance.FirstOrDefault()?.Type.Code ?? Et.I4) is Et.I1 or Et.I2 or Et.I4 or Et.I8;

    public CsType ClassType(int typeDef)
    {
        var info = P.Types[typeDef];
        var typeRef = new TypeRef { Code = info.IsValueType ? Et.ValueType : Et.Class, TypeDef = typeDef };
        return ToCs(typeRef);
    }

    public MethodSig Sig(int methodIndex) => _sigs.GetOrAdd(methodIndex, index =>
    {
        var method = P.Methods[index];
        var definition = method.Def;
        var parameters = new List<ParamSig>();
        for (int i = 0; i < definition.ParameterCount; i++)
        {
            int parameterIndex = definition.ParameterStart + i;
            if (parameterIndex < 0 || parameterIndex >= P.Meta.Parameters.Length) break;
            var parameter = P.Meta.Parameters[parameterIndex];
            var type = P.TypeTable.Get(parameter.TypeIndex);
            ushort attributes = P.ParamAttrs(parameterIndex);
            parameters.Add(new ParamSig(P.Names.Param(parameterIndex, i), type, type.ByRef, (attributes & 2) != 0 && (attributes & 1) == 0));
        }
        return new MethodSig
        {
            MethodIndex = index,
            Name = method.Name,
            DeclaringType = method.TypeIndex,
            IsStatic = method.IsStatic,
            Return = P.TypeTable.Get(definition.ReturnType),
            Params = parameters.ToArray(),
        };
    });

    public TypeRef Subst(TypeRef typeRef, TypeRef[] classArgs, TypeRef[] methodArgs)
    {
        if (classArgs.Length == 0 && methodArgs.Length == 0) return typeRef;
        switch (typeRef.Code)
        {
            case Et.Var or Et.MVar:
                {
                    if (typeRef.GenericParam < 0 || typeRef.GenericParam >= P.Meta.GenericParams.Length) return typeRef;
                    int num = P.Meta.GenericParams[typeRef.GenericParam].Num;
                    var arguments = typeRef.Code == Et.Var ? classArgs : methodArgs;
                    if (num >= arguments.Length) return typeRef;
                    var resolved = arguments[num];
                    return typeRef.ByRef && !resolved.ByRef ? new TypeRef { Code = resolved.Code, ByRef = true, TypeDef = resolved.TypeDef, Element = resolved.Element, Args = resolved.Args, Rank = resolved.Rank, GenericParam = resolved.GenericParam, GenericDefIsValueType = resolved.GenericDefIsValueType } : resolved;
                }
            case Et.SzArray or Et.Ptr or Et.Array when typeRef.Element is not null:
                return new TypeRef { Code = typeRef.Code, ByRef = typeRef.ByRef, Pinned = typeRef.Pinned, Element = Subst(typeRef.Element, classArgs, methodArgs), Rank = typeRef.Rank };
            case Et.GenericInst:
                return new TypeRef { Code = typeRef.Code, ByRef = typeRef.ByRef, Pinned = typeRef.Pinned, TypeDef = typeRef.TypeDef, Args = typeRef.Args.Select(a => Subst(a, classArgs, methodArgs)).ToArray(), GenericDefIsValueType = typeRef.GenericDefIsValueType };
            default: return typeRef;
        }
    }

    public MethodSig SigInstantiated(int methodIndex, TypeRef[] classArgs, TypeRef[]? methodArgs = null)
    {
        var definition = Sig(methodIndex);
        methodArgs ??= Array.Empty<TypeRef>();
        if (classArgs.Length == 0 && methodArgs.Length == 0) return definition;
        return new MethodSig
        {
            MethodIndex = definition.MethodIndex,
            Name = definition.Name,
            DeclaringType = definition.DeclaringType,
            IsStatic = definition.IsStatic,
            Return = Subst(definition.Return, classArgs, methodArgs),
            Params = definition.Params.Select(p => p with { Type = Subst(p.Type, classArgs, methodArgs) }).ToArray(),
        };
    }

    private readonly ConcurrentDictionary<int, MethodSig> _instSigs = new();

    public MethodSig Sig(int methodIndex, GenericMethodInfo? generic)
    {
        var definition = Sig(methodIndex);
        if (generic is null || (generic.ClassArgs.Length == 0 && generic.MethodArgs.Length == 0)) return definition;
        return _instSigs.GetOrAdd(generic.SpecIndex, _ => new MethodSig
        {
            MethodIndex = definition.MethodIndex,
            Name = definition.Name,
            DeclaringType = definition.DeclaringType,
            IsStatic = definition.IsStatic,
            Return = Subst(definition.Return, generic.ClassArgs, generic.MethodArgs),
            Params = definition.Params.Select(p => p with { Type = Subst(p.Type, generic.ClassArgs, generic.MethodArgs) }).ToArray(),
        });
    }

    public enum PassKind { Int, Float, Double, Hfa, SmallStruct, LargeStruct, Void }

    public PassKind Classify(TypeRef typeRef, out int size, out TypeLayout? layout)
    {
        layout = null;
        size = 8;
        if (typeRef.ByRef) return PassKind.Int;
        if (typeRef.Code == Et.Void) { size = 0; return PassKind.Void; }
        if (typeRef.Code == Et.R4) { size = 4; return PassKind.Float; }
        if (typeRef.Code == Et.R8) return PassKind.Double;
        if ((typeRef.Code == Et.ValueType || typeRef.Code == Et.GenericInst) && typeRef.IsValueType && typeRef.TypeDef >= 0)
        {
            var structLayout = Layout(typeRef);
            layout = structLayout;
            size = structLayout.Size;
            if (structLayout.IsEnum) return PassKind.Int;
            if (structLayout.IsHfa) return PassKind.Hfa;
            return size > 16 ? PassKind.LargeStruct : PassKind.SmallStruct;
        }
        size = SizeOf(typeRef, out _, out _);
        return PassKind.Int;
    }

    public List<ArgSlot> AssignArguments(MethodSig signature)
    {
        var slots = new List<ArgSlot>();
        int ngrn = 0, nsrn = 0, stack = 0;

        void Place(string name, TypeRef type, bool isThis)
        {
            var kind = Classify(type, out int size, out var slotLayout);
            ArgLoc location;
            switch (kind)
            {
                case PassKind.Float or PassKind.Double:
                    if (nsrn < 8) location = new FloatRegLoc(nsrn++);
                    else { location = new StackLoc(stack); stack += 8; }
                    break;
                case PassKind.Hfa:
                    if (nsrn + slotLayout!.HfaCount <= 8) { location = new HfaLoc(nsrn, slotLayout.HfaCount, slotLayout.HfaDouble); nsrn += slotLayout.HfaCount; }
                    else { nsrn = 8; location = new StackLoc(stack); stack += (size + 7) / 8 * 8; }
                    break;
                case PassKind.SmallStruct:
                    {
                        int registerCount = (size + 7) / 8;
                        if (ngrn + registerCount <= 8) { location = registerCount == 1 ? new IntRegLoc(ngrn) : new IntPairLoc(ngrn, registerCount); ngrn += registerCount; }
                        else { ngrn = 8; location = new StackLoc(stack); stack += registerCount * 8; }
                        break;
                    }
                case PassKind.LargeStruct:
                    if (ngrn < 8) location = new IndirectLoc(ngrn++);
                    else { location = new StackLoc(stack); stack += 8; }
                    break;
                default:
                    if (ngrn < 8) location = new IntRegLoc(ngrn++);
                    else { location = new StackLoc(stack); stack += 8; }
                    break;
            }
            slots.Add(new ArgSlot(name, type, location, isThis));
        }

        if (!signature.IsStatic)
            Place("this", new TypeRef { Code = P.Types[signature.DeclaringType].IsValueType ? Et.ValueType : Et.Class, TypeDef = signature.DeclaringType, ByRef = P.Types[signature.DeclaringType].IsValueType }, true);
        foreach (var parameter in signature.Params) Place(parameter.Name, parameter.Type, false);
        return slots;
    }

    public int ArgumentRegisterCount(IReadOnlyList<ArgSlot> slots) =>
        slots.Select(s => s.Loc switch { IntRegLoc r => r.Reg + 1, IntPairLoc p => p.FirstReg + p.Count, IndirectLoc i => i.Reg + 1, _ => 0 }).DefaultIfEmpty(0).Max();
}
