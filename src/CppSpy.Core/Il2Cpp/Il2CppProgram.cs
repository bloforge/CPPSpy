using System.Text;
using CppSpy.Core.Naming;

namespace CppSpy.Core.Il2Cpp;

public sealed class ImageInfo
{
    public required int Index { get; init; }
    public required string Name { get; init; }
    public required int FirstType { get; init; }
    public required int TypeCount { get; init; }
    public CodeGenModule? Module { get; init; }
    public string ShortName => Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? Name[..^4] : Name;
}

public sealed class TypeInfo
{
    public required int Index { get; init; }
    public required string RawName { get; init; }

    public required string Namespace { get; set; }
    public required int ImageIndex { get; init; }
    public int DeclaringIndex { get; set; } = -1;
    public List<int> Nested { get; } = new();
    public required TypeDef Def { get; init; }

    public string Name => TypeTable.StripArity(RawName);
    public int Arity => TypeTable.Arity(RawName);
    public bool IsInterface => (Def.Flags & 0x20) != 0;
    public bool IsEnum => Def.IsEnum;
    public bool IsValueType => Def.IsValueType;
    public bool IsAbstract => (Def.Flags & 0x80) != 0;
    public bool IsSealed => (Def.Flags & 0x100) != 0;
}

public sealed class MethodInfo
{
    public required int Index { get; init; }
    public required int TypeIndex { get; init; }
    public required string Name { get; init; }
    public required MethodDef Def { get; init; }
    public ulong Address { get; set; }

    public bool IsStatic => (Def.Flags & 0x10) != 0;
    public bool IsVirtual => (Def.Flags & 0x40) != 0;
    public bool IsAbstract => (Def.Flags & 0x400) != 0;
    public bool IsConstructor => Name is ".ctor" or ".cctor";
}

public sealed class GenericMethodInfo
{
    public required int SpecIndex { get; init; }
    public required int MethodDefIndex { get; init; }
    public required TypeRef[] ClassArgs { get; init; }
    public required TypeRef[] MethodArgs { get; init; }
    public ulong Address { get; set; }
}

public sealed class Il2CppProgram
{
    public required BinaryImage Image { get; init; }
    public required Il2CppMetadata Meta { get; init; }
    public required Il2CppRegistration Reg { get; init; }
    public required PtrReader Rd { get; init; }
    public required TypeTable TypeTable { get; init; }
    public required ImageInfo[] Images { get; init; }
    public required TypeInfo[] Types { get; init; }
    public required MethodInfo[] Methods { get; init; }
    public GenericMethodInfo[] GenericMethods { get; private set; } = Array.Empty<GenericMethodInfo>();

    private ProgramIndex? _index;

    public ProgramIndex Index => _index ??= new ProgramIndex(this);

    public void ResetIndex() => _index = null;

    public Dictionary<ulong, int> MethodByAddress { get; } = new();
    public Dictionary<ulong, List<int>> MethodsByAddress { get; } = new();
    public Dictionary<ulong, GenericMethodInfo> GenericByAddress { get; } = new();
    public Dictionary<ulong, List<GenericMethodInfo>> GenericMethodsByAddress { get; } = new();

    public static Result<Il2CppProgram> Build(BinaryImage image, Il2CppMetadata metadata)
    {
        var found = RegistrationFinder.Find(image, metadata);
        if (!found.IsOk) return Result<Il2CppProgram>.Fail(found.Error!);
        var reg = found.Value!;
        var reader = new PtrReader(image);
        var typeTable = new TypeTable(reader, reg, metadata);

        var modules = reg.Modules.ToDictionary(m => m.Name, StringComparer.Ordinal);
        var images = new ImageInfo[metadata.Images.Length];
        for (int i = 0; i < images.Length; i++)
        {
            var imageDef = metadata.Images[i];
            string name = metadata.GetString(imageDef.NameIndex);
            images[i] = new ImageInfo
            {
                Index = i,
                Name = name,
                FirstType = imageDef.TypeStart,
                TypeCount = (int)imageDef.TypeCount,
                Module = modules.GetValueOrDefault(name),
            };
        }

        var types = new TypeInfo[metadata.Types.Length];
        for (int i = 0; i < images.Length; i++)
            for (int t = images[i].FirstType; t < images[i].FirstType + images[i].TypeCount && t < types.Length; t++)
                types[t] = MakeType(metadata, t, i);
        for (int t = 0; t < types.Length; t++) types[t] ??= MakeType(metadata, t, -1);

        for (int t = 0; t < types.Length; t++)
        {
            var definition = metadata.Types[t];
            for (int k = 0; k < definition.NestedTypeCount; k++)
            {
                int nestedIndex = definition.NestedTypesStart + k;
                if (nestedIndex < 0 || nestedIndex >= metadata.NestedTypes.Length) continue;
                int nestedType = metadata.NestedTypes[nestedIndex];
                if (nestedType >= 0 && nestedType < types.Length) { types[nestedType].DeclaringIndex = t; types[t].Nested.Add(nestedType); }
            }
        }

        for (int t = 0; t < types.Length; t++)
        {
            int outer = t, guard = 0;
            while (types[outer].DeclaringIndex >= 0 && guard++ < 16) outer = types[outer].DeclaringIndex;
            if (outer != t) types[t].Namespace = types[outer].Namespace;
        }

        var methods = new MethodInfo[metadata.Methods.Length];
        for (int t = 0; t < types.Length; t++)
        {
            var typeDefinition = metadata.Types[t];
            for (int k = 0; k < typeDefinition.MethodCount; k++)
            {
                int methodIndex = typeDefinition.MethodStart + k;
                if (methodIndex < 0 || methodIndex >= methods.Length) continue;
                var methodDefinition = metadata.Methods[methodIndex];
                methods[methodIndex] = new MethodInfo { Index = methodIndex, TypeIndex = t, Name = metadata.GetString(methodDefinition.NameIndex), Def = methodDefinition };
            }
        }
        for (int methodSlot = 0; methodSlot < methods.Length; methodSlot++)
            methods[methodSlot] ??= new MethodInfo { Index = methodSlot, TypeIndex = metadata.Methods[methodSlot].DeclaringType, Name = metadata.GetString(metadata.Methods[methodSlot].NameIndex), Def = metadata.Methods[methodSlot] };

        var program = new Il2CppProgram { Image = image, Meta = metadata, Reg = reg, Rd = reader, TypeTable = typeTable, Images = images, Types = types, Methods = methods };
        typeTable.DisplayOverride = program.Names.OverrideType;
        typeTable.NamespaceOverride = program.Names.OverrideNamespace;
        program.ResolveMethodPointers();
        program.ResolveGenericMethods();
        return Result<Il2CppProgram>.Ok(program);
    }

    private static TypeInfo MakeType(Il2CppMetadata metadata, int typeIndex, int imageIndex) => new()
    {
        Index = typeIndex,
        RawName = metadata.GetString(metadata.Types[typeIndex].NameIndex),
        Namespace = metadata.GetString(metadata.Types[typeIndex].NamespaceIndex),
        ImageIndex = imageIndex,
        Def = metadata.Types[typeIndex],
    };

    internal static void AddAt<T>(Dictionary<ulong, List<T>> map, HashSet<(ulong, int)> seen, ulong address, int key, T item)
    {
        if (!seen.Add((address, key))) return;
        if (!map.TryGetValue(address, out var list)) map[address] = list = new List<T>();
        list.Add(item);
    }

    private void ResolveMethodPointers()
    {
        var seen = new HashSet<(ulong, int)>();
        foreach (var imageInfo in Images)
        {
            if (imageInfo.Module is not { } mod) continue;
            for (int t = imageInfo.FirstType; t < imageInfo.FirstType + imageInfo.TypeCount && t < Types.Length; t++)
            {
                var definition = Meta.Types[t];
                for (int k = 0; k < definition.MethodCount; k++)
                {
                    int methodIndex = definition.MethodStart + k;
                    if (methodIndex < 0 || methodIndex >= Methods.Length) continue;
                    uint rid = Methods[methodIndex].Def.Token & 0x00FFFFFF;
                    if (rid == 0 || rid > mod.MethodPointerCount) continue;
                    if (!Rd.TryPtr(mod.MethodPointers + (rid - 1) * 8, out ulong addr) || addr == 0 || !Rd.IsExecutable(addr)) continue;
                    Methods[methodIndex].Address = addr;
                    MethodByAddress.TryAdd(addr, methodIndex);
                    AddAt(MethodsByAddress, seen, addr, methodIndex, methodIndex);
                }
            }
        }
    }

    private void ResolveGenericMethods()
    {
        if (Reg.GenericMethodPointers == 0) return;

        var list = new List<GenericMethodInfo>();
        foreach (var (specIndex, ptrIndex) in GenericTableEntries())
        {
            if (ptrIndex < 0 || ptrIndex >= Reg.GenericMethodPointersCount) continue;
            ulong addr = Rd.Ptr(Reg.GenericMethodPointers + (ulong)ptrIndex * 8);
            if (addr == 0 || !Rd.IsExecutable(addr)) continue;
            if (ReadSpec(specIndex) is not { } spec || spec.MethodDefIndex < 0 || spec.MethodDefIndex >= Methods.Length) continue;
            var genericMethod = new GenericMethodInfo
            {
                SpecIndex = specIndex,
                MethodDefIndex = spec.MethodDefIndex,
                Address = addr,
                ClassArgs = GenericInstArgs(spec.ClassInstIndex),
                MethodArgs = GenericInstArgs(spec.MethodInstIndex),
            };
            list.Add(genericMethod);
            GenericByAddress.TryAdd(addr, genericMethod);
            if (!GenericMethodsByAddress.TryGetValue(addr, out var variants))
                GenericMethodsByAddress[addr] = variants = new List<GenericMethodInfo>();
            if (!variants.Any(existing => existing.SpecIndex == specIndex))
                variants.Add(genericMethod);
        }
        GenericMethods = list.ToArray();
    }

    private IEnumerable<(int SpecIndex, int PointerIndex)> GenericTableEntries()
    {
        if (Meta.GenericMethodTable is { } table)
        {
            foreach (var entry in table) yield return (entry.SpecIndex, entry.PointerIndex);
            yield break;
        }
        if (Reg.MethodSpecsCount <= 0 || Reg.GenericMethodTableCount <= 0) yield break;
        ulong stride = Reg.GenericMethodTableStride is 12 or 16 ? (ulong)Reg.GenericMethodTableStride : GenericMethodTableStride();
        for (long j = 0; j < Reg.GenericMethodTableCount; j++)
        {
            ulong entry = Reg.GenericMethodTable + (ulong)j * stride;
            if (!Rd.IsMapped(entry, (int)stride)) yield break;
            yield return (Rd.I32(entry), Rd.I32(entry + 4));
        }
    }

    private MethodSpecDef? ReadSpec(int index)
    {
        if (Meta.MethodSpecs is { } specs) return index >= 0 && index < specs.Length ? specs[index] : null;
        if (index < 0 || index >= Reg.MethodSpecsCount || Reg.MethodSpecs == 0) return null;
        ulong spec = Reg.MethodSpecs + (ulong)index * 12;
        if (!Rd.IsMapped(spec, 12)) return null;
        return new MethodSpecDef(Rd.I32(spec), Rd.I32(spec + 4), Rd.I32(spec + 8));
    }

    private ulong GenericMethodTableStride()
    {
        if (Meta.Version >= 29) return 16;
        long sampled = Math.Min(Reg.GenericMethodTableCount, 256);
        int noThunk = 0, read = 0;
        for (long j = 0; j < sampled; j++)
        {
            ulong thunk = Reg.GenericMethodTable + (ulong)j * 16 + 12;
            if (!Rd.IsMapped(thunk, 4)) break;
            read++;
            if (Rd.I32(thunk) == -1) noThunk++;
        }
        return read > 0 && noThunk * 2 >= read ? 16UL : 12UL;
    }

    private Dictionary<ulong, (UsageKind Kind, int Index)>? _legacyUsages;

    private Dictionary<ulong, (UsageKind Kind, int Index)> LegacyUsages => _legacyUsages ??= BuildLegacyUsages();

    private Dictionary<ulong, (UsageKind Kind, int Index)> BuildLegacyUsages()
    {
        var usages = new Dictionary<ulong, (UsageKind Kind, int Index)>();
        if (Reg.MetadataUsages == 0 || Reg.MetadataUsagesCount <= 0) return usages;
        foreach (var pair in Meta.UsagePairs)
        {
            if (pair.DestinationIndex >= Reg.MetadataUsagesCount) continue;
            uint kindCode = pair.EncodedSourceIndex >> 29;
            if (kindCode is < 1 or > 6) continue;
            if (!Rd.TryPtr(Reg.MetadataUsages + (ulong)pair.DestinationIndex * 8, out ulong slot) || slot == 0) continue;
            usages.TryAdd(slot, ((UsageKind)kindCode, (int)(pair.EncodedSourceIndex & 0x1FFFFFFF)));
        }
        return usages;
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, GenericMethodInfo?> _specs = new();

    public GenericMethodInfo? Spec(int specIndex) => _specs.GetOrAdd(specIndex, i =>
    {
        if (ReadSpec(i) is not { } spec || spec.MethodDefIndex < 0 || spec.MethodDefIndex >= Methods.Length) return null;
        return new GenericMethodInfo { SpecIndex = i, MethodDefIndex = spec.MethodDefIndex, ClassArgs = GenericInstArgs(spec.ClassInstIndex), MethodArgs = GenericInstArgs(spec.MethodInstIndex) };
    });

    private TypeRef[] GenericInstArgs(int instIndex)
    {
        if (instIndex < 0 || instIndex >= Reg.GenericInstsCount) return Array.Empty<TypeRef>();
        ulong inst = Rd.Ptr(Reg.GenericInsts + (ulong)instIndex * 8);
        uint argc = Rd.U32(inst);
        ulong argv = Rd.Ptr(inst + 8);
        var args = new TypeRef[argc];
        for (uint i = 0; i < argc; i++) args[i] = TypeTable.Decode(Rd.Ptr(argv + i * 8));
        return args;
    }

    private bool? _looksBeeByteObfuscated;

    public bool LooksBeeByteObfuscated => _looksBeeByteObfuscated ??= Analysis.BeeByteHeuristics.LooksObfuscated(this);

    private StableNames? _names;

    public StableNames Names => _names ??= new StableNames(this);

    public string FieldDisplayName(int fieldIndex)
    {
        if (fieldIndex < 0 || fieldIndex >= Meta.Fields.Length) return "field";
        return Names.Field(fieldIndex);
    }

    public string TypeName(int typeDef, bool full = true) => TypeTable.DefinitionName(typeDef, full, withGenericParams: true);

    public string MethodSymbol(MethodInfo method)
    {
        string namespaceName = Types[method.TypeIndex].Namespace;
        string type = TypeTable.DefinitionName(method.TypeIndex, full: false, withGenericParams: false);
        return (namespaceName.Length > 0 ? namespaceName + "." : "") + type + "$$" + method.Name;
    }

    public string MethodDisplay(MethodInfo method)
    {
        string namespaceName = Types[method.TypeIndex].Namespace;
        string type = TypeTable.DefinitionName(method.TypeIndex, full: false, withGenericParams: false);
        return (namespaceName.Length > 0 ? namespaceName + "." : "") + type + "." + Names.Method(method.Index);
    }

    public string GenericMethodDisplay(GenericMethodInfo g)
    {
        var method = Methods[g.MethodDefIndex];
        var builder = new StringBuilder();
        var type = Types[method.TypeIndex];
        if (type.Namespace.Length > 0) builder.Append(type.Namespace).Append('.');
        builder.Append(TypeTable.DefinitionName(method.TypeIndex, full: false, withGenericParams: false));
        if (g.ClassArgs.Length > 0) builder.Append('<').Append(string.Join(", ", g.ClassArgs.Select(a => TypeTable.Name(a)))).Append('>');
        builder.Append('.').Append(Names.Method(g.MethodDefIndex));
        if (g.MethodArgs.Length > 0) builder.Append('<').Append(string.Join(", ", g.MethodArgs.Select(a => TypeTable.Name(a)))).Append('>');
        return builder.ToString();
    }

    public IReadOnlyList<string> MethodGenericParams(MethodInfo method)
    {
        if (method.Def.GenericContainerIndex < 0 || method.Def.GenericContainerIndex >= Meta.GenericContainers.Length) return Array.Empty<string>();
        var container = Meta.GenericContainers[method.Def.GenericContainerIndex];
        var names = new List<string>();
        for (int i = container.GenericParameterStart; i < container.GenericParameterStart + container.TypeArgc && i < Meta.GenericParams.Length; i++)
            names.Add(Meta.GetString(Meta.GenericParams[i].NameIndex));
        return names;
    }

    public IEnumerable<int> TypeMethods(int typeDef)
    {
        var definition = Meta.Types[typeDef];
        for (int k = 0; k < definition.MethodCount; k++) yield return definition.MethodStart + k;
    }

    public IEnumerable<int> TypeFields(int typeDef)
    {
        var definition = Meta.Types[typeDef];
        for (int k = 0; k < definition.FieldCount; k++) yield return definition.FieldStart + k;
    }

    public int FieldOffset(int typeDef, int fieldInTypeIndex)
    {
        if (Reg.FieldOffsets == 0 || typeDef < 0 || typeDef >= Reg.FieldOffsetsCount) return -1;
        ulong array = Rd.Ptr(Reg.FieldOffsets + (ulong)typeDef * 8);
        if (array == 0 || !Rd.IsMapped(array + (ulong)fieldInTypeIndex * 4, 4)) return -1;
        return Rd.I32(array + (ulong)fieldInTypeIndex * 4);
    }

    public ushort FieldAttributes(int fieldIndex)
    {
        int typeIndex = Meta.Fields[fieldIndex].TypeIndex;
        if (typeIndex < 0 || typeIndex >= TypeTable.Count) return 0;
        ulong typePointer = Rd.Ptr(Reg.Types + (ulong)typeIndex * 8);
        return (ushort)(Rd.U32(typePointer + 8) & 0xFFFF);
    }

    public ushort ParamAttrs(int paramIndex)
    {
        int typeIndex = Meta.Parameters[paramIndex].TypeIndex;
        if (typeIndex < 0 || typeIndex >= TypeTable.Count) return 0;
        ulong typePointer = Rd.Ptr(Reg.Types + (ulong)typeIndex * 8);
        return (ushort)(Rd.U32(typePointer + 8) & 0xFFFF);
    }

    public enum UsageKind { None = 0, TypeInfo = 1, Type = 2, MethodDef = 3, FieldInfo = 4, StringLiteral = 5, MethodRef = 6 }

    public bool TryDecodeUsage(ulong slotAddr, out UsageKind kind, out int index)
    {
        kind = UsageKind.None;
        index = -1;
        if (Meta.Version < 27)
        {
            if (Image.Relocations.TryGet(slotAddr, out var target) && LegacyUsages.ContainsKey(target)) slotAddr = target;
            if (!LegacyUsages.TryGetValue(slotAddr, out var usage)) return false;
            (kind, index) = usage;
            return true;
        }
        if (Image.Relocations.TryGet(slotAddr, out var through) && through != 0 && Rd.IsMapped(through, 8)) slotAddr = through;
        if (!Rd.IsMapped(slotAddr, 8)) return false;
        ulong slotValue = Rd.U64(slotAddr);
        if (slotValue >> 32 != 0 || (slotValue & 1) == 0) return false;
        uint kindCode = UsageKindCode(slotValue, Meta.Version);
        if (kindCode is < 1 or > 6) return false;
        kind = (UsageKind)kindCode;
        index = (int)((slotValue & 0x1FFFFFFE) >> 1);
        return true;
    }

    internal static uint UsageKindCode(ulong slotValue, int version)
    {
        uint kindCode = (uint)(slotValue >> 29);
        return version >= 108 && kindCode >= 2 ? kindCode + 1 : kindCode;
    }

    public IEnumerable<(ulong Addr, UsageKind Kind, int Index)> UsageSlots()
    {
        if (Meta.Version < 27)
        {
            foreach (var (address, usage) in LegacyUsages.OrderBy(pair => pair.Key)) yield return (address, usage.Kind, usage.Index);
            yield break;
        }
        foreach (var section in Image.Sections.Where(s => s.IsAlloc && s.HasFileData && !s.IsExec && s.Flags.Contains('W') && s.Name.StartsWith(".data", StringComparison.Ordinal)))
        {
            for (ulong address = (section.Addr + 7) & ~7UL; address + 8 <= section.Addr + section.Size; address += 8)
            {
                if (Image.Relocations.TryGet(address, out _)) continue;
                ulong slotValue = Rd.U64(address);
                if (slotValue >> 32 != 0 || (slotValue & 1) == 0 || (slotValue >> 29) is < 1 or > 6) continue;
                if (TryDecodeUsage(address, out var kind, out int index)) yield return (address, kind, index);
            }
        }
    }

    public string? DescribeUsage(ulong slotAddr)
    {
        if (!TryDecodeUsage(slotAddr, out var kind, out int index)) return null;
        switch (kind)
        {
            case UsageKind.TypeInfo:
            case UsageKind.Type:
                return (kind == UsageKind.TypeInfo ? "typeinfo " : "type ") + TypeTable.Name(index, full: true);
            case UsageKind.MethodDef:
                return index >= 0 && index < Methods.Length ? "method " + MethodDisplay(Methods[index]) : null;
            case UsageKind.FieldInfo:
                if (index < 0 || index >= Meta.FieldRefs.Length) return null;
                var fieldRef = Meta.FieldRefs[index];
                var type = TypeTable.Get(fieldRef.TypeIndex);
                return type.TypeDef >= 0 && fieldRef.FieldIndex >= 0 && type.TypeDef < Meta.Types.Length && Meta.Types[type.TypeDef].FieldStart + fieldRef.FieldIndex < Meta.Fields.Length
                    ? "field " + TypeTable.Name(fieldRef.TypeIndex) + "." + FieldDisplayName(Meta.Types[type.TypeDef].FieldStart + fieldRef.FieldIndex)
                    : null;
            case UsageKind.StringLiteral:
                return "\"" + Escape(Meta.GetStringLiteral(index)) + "\"";
            case UsageKind.MethodRef:
                return ReadSpec(index) is { MethodDefIndex: var def } && def >= 0 && def < Methods.Length ? "method " + MethodDisplay(Methods[def]) + "<>" : null;
        }
        return null;
    }

    private static string Escape(string text)
    {
        var builder = new StringBuilder();
        foreach (char c in text.Length > 80 ? text[..80] : text)
            builder.Append(c switch { '\n' => "\\n", '\r' => "\\r", '\t' => "\\t", '"' => "\\\"", '\\' => "\\\\", < ' ' => "?", _ => c.ToString() });
        if (text.Length > 80) builder.Append("...");
        return builder.ToString();
    }
}
