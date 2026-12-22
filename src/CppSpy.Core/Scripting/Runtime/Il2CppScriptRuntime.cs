using System.Buffers.Binary;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Runtime;

public sealed class Il2CppScriptRuntime : IScriptRuntime
{
    private const uint NoSlot = 0xFFFF;
    private const int VtableEntrySize = 16;
    private const ushort LiteralFieldAttribute = 0x0040;
    private const ushort StaticFieldAttribute = 0x0010;
    private const string VtableUnknown = "vtable offset is not detected for this build";
    private const string StaticFieldDataExport = "il2cpp_class_get_static_field_data";

    private static readonly Dictionary<ScriptRuntimeHelper, string> HelperExports = new()
    {
        [ScriptRuntimeHelper.ObjectNew] = "il2cpp_object_new",
        [ScriptRuntimeHelper.ArrayNewSpecific] = "il2cpp_array_new_specific",
        [ScriptRuntimeHelper.ValueBox] = "il2cpp_value_box",
        [ScriptRuntimeHelper.ObjectUnbox] = "il2cpp_object_unbox",
        [ScriptRuntimeHelper.RaiseException] = "il2cpp_raise_exception",
        [ScriptRuntimeHelper.RuntimeClassInit] = "il2cpp_runtime_class_init",
        [ScriptRuntimeHelper.StringNew] = "il2cpp_string_new",
        [ScriptRuntimeHelper.GetCorlib] = "il2cpp_get_corlib",
        [ScriptRuntimeHelper.ExceptionFromNameMessage] = "il2cpp_exception_from_name_msg",
        [ScriptRuntimeHelper.ClassIsAssignableFrom] = "il2cpp_class_is_assignable_from",
        [ScriptRuntimeHelper.ObjectGetClass] = "il2cpp_object_get_class",
        [ScriptRuntimeHelper.DomainGet] = "il2cpp_domain_get",
        [ScriptRuntimeHelper.DomainAssemblyOpen] = "il2cpp_domain_assembly_open",
        [ScriptRuntimeHelper.AssemblyGetImage] = "il2cpp_assembly_get_image",
        [ScriptRuntimeHelper.ClassFromName] = "il2cpp_class_from_name",
        [ScriptRuntimeHelper.ClassGetMethodFromName] = "il2cpp_class_get_method_from_name",
        [ScriptRuntimeHelper.ResolveIcall] = "il2cpp_resolve_icall",
        [ScriptRuntimeHelper.ClassGetType] = "il2cpp_class_get_type",
        [ScriptRuntimeHelper.TypeGetObject] = "il2cpp_type_get_object",
        [ScriptRuntimeHelper.ObjectGetVirtualMethod] = "il2cpp_object_get_virtual_method",
        [ScriptRuntimeHelper.ClassGetStaticFieldData] = "il2cpp_class_get_static_field_data",
        [ScriptRuntimeHelper.ClassFromType] = "il2cpp_class_from_type",
        [ScriptRuntimeHelper.ClassGetMethods] = "il2cpp_class_get_methods",
        [ScriptRuntimeHelper.MethodGetToken] = "il2cpp_method_get_token",
    };

    private static readonly Dictionary<ScriptRuntimeHelper, string> ImportedHelpers = new()
    {
        [ScriptRuntimeHelper.Fmod] = "fmod",
        [ScriptRuntimeHelper.Fmodf] = "fmodf",
    };

    private readonly BinaryImage _image;
    private readonly Il2CppModel _model;
    private readonly Lazy<Dictionary<(Il2CppProgram.UsageKind Kind, int Index), ulong>> _usages;
    private readonly Lazy<Dictionary<string, ulong>> _typeInfoSlots;
    private readonly Lazy<Dictionary<int, ulong>> _genericMethods;
    private readonly Lazy<int[]> _fieldOwners;
    private readonly Lazy<Dictionary<string, Symbol>> _exports;
    private readonly Lazy<Result<int>> _staticFields;
    private readonly Lazy<int?> _vtableStart;
    private readonly Lazy<Dictionary<string, int>> _literalIndices;
    private readonly Lazy<Dictionary<string, int>> _typeIndexes;
    private readonly Lazy<ulong?> _initializer;

    public Il2CppScriptRuntime(Il2CppProgram program, BinaryImage image)
    {
        Program = program;
        _image = image;
        _model = new Il2CppModel(program);
        _usages = new(BuildUsages);
        _typeInfoSlots = new(BuildTypeInfoSlots);
        _genericMethods = new(BuildGenericMethods);
        _fieldOwners = new(BuildFieldOwners);
        _exports = new(BuildExports);
        _staticFields = new(DetectStaticFields);
        _vtableStart = new(() => ClassLayoutProbe.VtableStart(image));
        _literalIndices = new(BuildLiteralIndices);
        _typeIndexes = new(BuildTypeIndexes);
        _initializer = new(() => program.Meta.Version < 27 ? null : MetadataInitProbe.Find(program, _usages.Value.Values.ToHashSet()));
    }

    public Il2CppProgram Program { get; }

    public ulong? MetadataInitializer => _initializer.Value;

    public Result<ulong> MethodAddress(int methodIndex)
    {
        if (!IsMethod(methodIndex)) return Result<ulong>.Fail("method index out of range");
        ulong address = Program.Methods[methodIndex].Address;
        return address == 0 ? Result<ulong>.Fail("method has no code address") : Result<ulong>.Ok(address);
    }

    public Result<ulong> MethodInfoSlot(int methodIndex) =>
        UsageSlot(Il2CppProgram.UsageKind.MethodDef, methodIndex, "method info slot not found");

    public Result<ulong> GenericMethodAddress(int specIndex) =>
        _genericMethods.Value.TryGetValue(specIndex, out ulong address)
            ? Result<ulong>.Ok(address)
            : Result<ulong>.Fail("generic method instance has no code address");

    public Result<ulong> GenericMethodInfoSlot(int specIndex) =>
        UsageSlot(Il2CppProgram.UsageKind.MethodRef, specIndex, "generic method info slot not found");

    public Result<ulong> TypeInfoSlot(TypeRef type)
    {
        string key = Program.TypeTable.Name(type, full: true);
        return _typeInfoSlots.Value.TryGetValue(key, out ulong address) && MetadataInitializer is not null
            ? Result<ulong>.Ok(address)
            : Result<ulong>.Fail("type info slot not found");
    }

    public Result<ulong> StringLiteralSlot(int literalIndex)
    {
        if (literalIndex < 0 || literalIndex >= Program.Meta.StringLiterals.Length) return Result<ulong>.Fail("string literal index out of range");
        return UsageSlot(Il2CppProgram.UsageKind.StringLiteral, literalIndex, "string literal slot not found");
    }

    public Result<int> StringLiteralIndex(string text) =>
        _literalIndices.Value.TryGetValue(text, out int index) ? Result<int>.Ok(index) : Result<int>.Fail("string literal not found in the binary");

    public Result<ulong> StringLiteralSlot(string text) =>
        StringLiteralIndex(text) is { IsOk: true, Value: { } index } ? StringLiteralSlot(index) : Result<ulong>.Fail("string literal not found in the binary");

    public Result<int> FieldOffset(int fieldIndex)
    {
        if (fieldIndex < 0 || fieldIndex >= _fieldOwners.Value.Length || _fieldOwners.Value[fieldIndex] < 0) return Result<int>.Fail("field index out of range");
        int owner = _fieldOwners.Value[fieldIndex];
        if (_model.IsGenericDef(owner)) return Result<int>.Fail("field of a generic type needs an instance layout");
        if ((Program.FieldAttributes(fieldIndex) & LiteralFieldAttribute) != 0) return Result<int>.Fail("constant field has no storage");
        int offset = Program.FieldOffset(owner, fieldIndex - Program.Meta.Types[owner].FieldStart);
        return offset < 0 ? Result<int>.Fail("field has no offset") : Result<int>.Ok(offset);
    }

    public Result<int> FieldOffset(TypeRef instance, int fieldIndex)
    {
        if (!_model.IsGenericDef(instance.TypeDef) || instance.Args.Length == 0) return FieldOffset(fieldIndex);
        if (instance.IsValueType) return Result<int>.Fail("value type generic instance fields are not supported");
        if (Il2CppModel.IsOpen(instance)) return Result<int>.Fail("open generic instance has no field layout");
        var layout = _model.Layout(instance);
        if (!layout.SizeKnown) return Result<int>.Fail("generic instance layout is not known");
        return layout.Instance.FirstOrDefault(slot => slot.FieldIndex == fieldIndex) is { } field
            ? Result<int>.Ok(field.Offset)
            : Result<int>.Fail("field is not an instance field of the generic instance");
    }

    public Result<int> StaticFieldsOffset() => _staticFields.Value;

    public Result<int> VirtualEntryOffset(int methodIndex)
    {
        if (!IsMethod(methodIndex)) return Result<int>.Fail("method index out of range");
        var method = Program.Methods[methodIndex];
        if (Program.Types[method.TypeIndex].IsInterface) return Result<int>.Fail("interface method needs an interface entry");
        if (method.Def.Slot == NoSlot) return Result<int>.Fail("method has no vtable slot");
        return _vtableStart.Value is { } vtableStart
            ? Result<int>.Ok(vtableStart + method.Def.Slot * VtableEntrySize)
            : Result<int>.Fail(VtableUnknown);
    }

    public Result<int> InterfaceEntryOffset(int implementingTypeIndex, int methodIndex)
    {
        if (implementingTypeIndex < 0 || implementingTypeIndex >= Program.Types.Length) return Result<int>.Fail("type index out of range");
        if (!IsMethod(methodIndex)) return Result<int>.Fail("method index out of range");
        var method = Program.Methods[methodIndex];
        if (!Program.Types[method.TypeIndex].IsInterface) return Result<int>.Fail("method is not an interface method");
        if (method.Def.Slot == NoSlot) return Result<int>.Fail("interface method has no slot");
        var definition = Program.Meta.Types[implementingTypeIndex];
        for (int k = 0; k < definition.InterfaceOffsetsCount; k++)
        {
            int pairIndex = definition.InterfaceOffsetsStart + k;
            if (pairIndex < 0 || pairIndex >= Program.Meta.InterfaceOffsets.Length) break;
            var pair = Program.Meta.InterfaceOffsets[pairIndex];
            if (Program.TypeTable.Get(pair.TypeIndex).TypeDef != method.TypeIndex) continue;
            return _vtableStart.Value is { } vtableStart
                ? Result<int>.Ok(vtableStart + (pair.Offset + method.Def.Slot) * VtableEntrySize)
                : Result<int>.Fail(VtableUnknown);
        }
        return Result<int>.Fail("type does not implement the interface");
    }

    public Result<ScriptValueLayout> ValueTypeLayout(TypeRef type)
    {
        if (!type.IsValueType && !type.IsPrimitive) return Result<ScriptValueLayout>.Fail("type is not a value type");
        int size = _model.SizeOf(type, out int align, out bool known);
        if (!known) return Result<ScriptValueLayout>.Fail("value type size is not known");
        var leaves = new List<byte>();
        if (type.IsValueType) CollectLeaves(type, leaves);
        var (count, homogeneousSize) = HomogeneousAggregate.Shape(leaves);
        return Result<ScriptValueLayout>.Ok(new ScriptValueLayout(size, align, true) { HomogeneousCount = count, HomogeneousSize = homogeneousSize });
    }

    private void CollectLeaves(TypeRef type, List<byte> leaves)
    {
        if (type.IsPrimitive || !type.IsValueType || type.TypeDef < 0)
        {
            leaves.Add(type.Code);
            return;
        }
        foreach (var field in _model.Layout(type).Instance) CollectLeaves(field.Type, leaves);
    }

    public Result<ulong> RuntimeHelper(ScriptRuntimeHelper helper)
    {
        if (ImportedHelpers.TryGetValue(helper, out string? importName)) return ImportAddress(importName);
        if (!HelperExports.TryGetValue(helper, out string? name)) return Result<ulong>.Fail("unknown runtime helper");
        if (!_exports.Value.TryGetValue(name, out var export)) return Result<ulong>.Fail($"runtime export {name} not found");
        return _image.SectionAt(export.Addr) is { IsExec: true }
            ? Result<ulong>.Ok(export.Addr)
            : Result<ulong>.Fail($"runtime export {name} is not code");
    }

    private Result<ulong> ImportAddress(string name) =>
        _image.Imports.FirstOrDefault(import => import.PltAddr != 0 && import.Name == name) is { } import
            ? Result<ulong>.Ok(import.PltAddr)
            : Result<ulong>.Fail($"runtime import {name} not found");

    public Result<RuntimeLookup> PlanClassLookup(int typeIndex)
    {
        if (typeIndex < 0 || typeIndex >= Program.Types.Length) return Result<RuntimeLookup>.Fail("type index out of range");
        var type = Program.Types[typeIndex];
        if (type.ImageIndex < 0 || type.ImageIndex >= Program.Images.Length) return Result<RuntimeLookup>.Fail("type has no image");
        if (type.Arity > 0) return Result<RuntimeLookup>.Fail("generic type lookup is not supported");
        if (type.DeclaringIndex >= 0) return PlanNestedClassLookup(typeIndex);
        var steps = new List<RuntimeLookupStep>
        {
            new(ScriptRuntimeHelper.DomainGet, []),
            new(ScriptRuntimeHelper.DomainAssemblyOpen, [RuntimeLookupArgument.Previous, RuntimeLookupArgument.Text(0)]),
            new(ScriptRuntimeHelper.AssemblyGetImage, [RuntimeLookupArgument.Previous]),
            new(ScriptRuntimeHelper.ClassFromName, [RuntimeLookupArgument.Previous, RuntimeLookupArgument.Text(1), RuntimeLookupArgument.Text(2)]),
        };
        var texts = new List<string> { Program.Images[type.ImageIndex].ShortName, type.Namespace, type.RawName };
        return ValidateLookup(new RuntimeLookup(steps, texts));
    }

    private Result<RuntimeLookup> PlanNestedClassLookup(int typeIndex)
    {
        for (int outer = Program.Types[typeIndex].DeclaringIndex, depth = 0; outer >= 0 && depth < 16; outer = Program.Types[outer].DeclaringIndex, depth++)
        {
            if (Program.Types[outer].Arity > 0) return Result<RuntimeLookup>.Fail("nested type of a generic type lookup is not supported");
        }
        int byval = Program.Meta.Types[typeIndex].ByvalTypeIndex;
        if (byval < 0 || byval >= Program.Reg.TypesCount) return Result<RuntimeLookup>.Fail("nested type has no type index");
        ulong typePointer = Program.Rd.Ptr(Program.Reg.Types + (ulong)byval * 8);
        if (typePointer == 0) return Result<RuntimeLookup>.Fail("nested type has no type address");
        return ValidateLookup(new RuntimeLookup([new(ScriptRuntimeHelper.ClassFromType, [RuntimeLookupArgument.Pointer(typePointer)])], []));
    }

    public Result<RuntimeLookup> PlanMethodLookup(int methodIndex)
    {
        if (!IsMethod(methodIndex)) return Result<RuntimeLookup>.Fail("method index out of range");
        var method = Program.Methods[methodIndex];
        if (method.Def.GenericContainerIndex >= 0) return Result<RuntimeLookup>.Fail("generic method lookup is not supported");
        var owner = PlanClassLookup(method.TypeIndex);
        if (!owner.IsOk) return owner;
        if (IsOverloaded(method)) return PlanMethodSearch(owner.Value!, method);
        var texts = new List<string>(owner.Value!.Texts) { method.Name };
        var steps = new List<RuntimeLookupStep>(owner.Value.Steps)
        {
            new(ScriptRuntimeHelper.ClassGetMethodFromName, [RuntimeLookupArgument.Previous, RuntimeLookupArgument.Text(owner.Value.Texts.Count), RuntimeLookupArgument.Integer(method.Def.ParameterCount)]),
        };
        return ValidateLookup(new RuntimeLookup(steps, texts));
    }

    public Result<RuntimeLookup> PlanIcallLookup(string name)
    {
        if (string.IsNullOrEmpty(name)) return Result<RuntimeLookup>.Fail("icall name is empty");
        if (name.Contains('\0')) return Result<RuntimeLookup>.Fail("icall name is not a plain string");
        return ValidateLookup(new RuntimeLookup([new(ScriptRuntimeHelper.ResolveIcall, [RuntimeLookupArgument.Text(0)])], [name]));
    }

    private bool IsOverloaded(MethodInfo method) =>
        Program.Methods.Count(other => other.TypeIndex == method.TypeIndex && other.Name == method.Name && other.Def.ParameterCount == method.Def.ParameterCount) > 1;

    private Result<RuntimeLookup> PlanMethodSearch(RuntimeLookup owner, MethodInfo method)
    {
        if (method.Def.Token == 0) return Result<RuntimeLookup>.Fail("overloaded method has no token");
        return ValidateLookup(new RuntimeLookup(owner.Steps, owner.Texts, method.Def.Token));
    }

    private Result<RuntimeLookup> ValidateLookup(RuntimeLookup lookup)
    {
        var helpers = lookup.Steps.Select(step => step.Helper).ToList();
        if (lookup.MethodToken != 0) helpers.AddRange([ScriptRuntimeHelper.ClassGetMethods, ScriptRuntimeHelper.MethodGetToken]);
        foreach (var helper in helpers)
        {
            var address = RuntimeHelper(helper);
            if (!address.IsOk) return Result<RuntimeLookup>.Fail(address.Error!);
        }
        return Result<RuntimeLookup>.Ok(lookup);
    }

    public Result<RuntimeLookup> PlanStaticDataLookup(int typeIndex)
    {
        if (typeIndex < 0 || typeIndex >= Program.Types.Length) return Result<RuntimeLookup>.Fail("type index out of range");
        var definition = Program.Meta.Types[typeIndex];
        if (!HasStaticField(definition)) return Result<RuntimeLookup>.Fail("type has no static fields");
        var owner = PlanClassLookup(typeIndex);
        if (!owner.IsOk) return owner;
        var steps = new List<RuntimeLookupStep>(owner.Value!.Steps) { new(ScriptRuntimeHelper.ClassGetStaticFieldData, [RuntimeLookupArgument.Previous]) };
        return ValidateLookup(new RuntimeLookup(steps, owner.Value.Texts));
    }

    public Result<RuntimeLookup> PlanInstanceMethodLookup(TypeRef instance, int methodIndex)
    {
        if (!IsMethod(methodIndex)) return Result<RuntimeLookup>.Fail("method index out of range");
        var method = Program.Methods[methodIndex];
        if (instance.TypeDef != method.TypeIndex) return Result<RuntimeLookup>.Fail("method is not a member of the generic instance");
        if (method.Def.GenericContainerIndex >= 0) return Result<RuntimeLookup>.Fail("generic method lookup is not supported");
        var owner = PlanInstanceClassLookup(instance);
        if (!owner.IsOk) return owner;
        if (IsOverloaded(method)) return PlanMethodSearch(owner.Value!, method);
        var texts = new List<string>(owner.Value!.Texts) { method.Name };
        var steps = new List<RuntimeLookupStep>(owner.Value.Steps)
        {
            new(ScriptRuntimeHelper.ClassGetMethodFromName, [RuntimeLookupArgument.Previous, RuntimeLookupArgument.Text(0), RuntimeLookupArgument.Integer(method.Def.ParameterCount)]),
        };
        return ValidateLookup(new RuntimeLookup(steps, texts));
    }

    private Result<RuntimeLookup> PlanInstanceClassLookup(TypeRef instance)
    {
        if (instance.Args.Length == 0 || Il2CppModel.IsOpen(instance)) return Result<RuntimeLookup>.Fail("open generic instance has no class");
        if (!_typeIndexes.Value.TryGetValue(Program.TypeTable.Name(instance, full: true), out int index)) return Result<RuntimeLookup>.Fail("generic instance is not in the binary");
        ulong typePointer = Program.Rd.Ptr(Program.Reg.Types + (ulong)index * 8);
        if (typePointer == 0) return Result<RuntimeLookup>.Fail("generic instance has no type address");
        return ValidateLookup(new RuntimeLookup([new(ScriptRuntimeHelper.ClassFromType, [RuntimeLookupArgument.Pointer(typePointer)])], []));
    }

    private bool HasStaticField(TypeDef definition)
    {
        for (int k = 0; k < definition.FieldCount; k++)
        {
            int field = definition.FieldStart + k;
            if (field < Program.Meta.Fields.Length && (Program.FieldAttributes(field) & StaticFieldAttribute) != 0) return true;
        }
        return false;
    }

    private bool IsMethod(int methodIndex) => methodIndex >= 0 && methodIndex < Program.Methods.Length;

    private Result<ulong> UsageSlot(Il2CppProgram.UsageKind kind, int index, string missing) =>
        !_usages.Value.TryGetValue((kind, index), out ulong address) ? Result<ulong>.Fail(missing)
        : MetadataInitializer is null ? Result<ulong>.Fail(missing + ": the function that fills it was not found in this build")
        : Result<ulong>.Ok(address);

    private Dictionary<(Il2CppProgram.UsageKind Kind, int Index), ulong> BuildUsages()
    {
        var usages = new Dictionary<(Il2CppProgram.UsageKind Kind, int Index), ulong>();
        foreach (var (address, kind, index) in Program.UsageSlots()) usages.TryAdd((kind, index), address);
        return usages;
    }

    private Dictionary<string, ulong> BuildTypeInfoSlots()
    {
        var slots = new Dictionary<string, ulong>(StringComparer.Ordinal);
        foreach (var ((kind, index), address) in _usages.Value)
            if (kind == Il2CppProgram.UsageKind.TypeInfo) slots.TryAdd(Program.TypeTable.Name(index, full: true), address);
        return slots;
    }

    private Dictionary<int, ulong> BuildGenericMethods()
    {
        var methods = new Dictionary<int, ulong>();
        foreach (var generic in Program.GenericMethods) methods.TryAdd(generic.SpecIndex, generic.Address);
        return methods;
    }

    private int[] BuildFieldOwners()
    {
        var owners = new int[Program.Meta.Fields.Length];
        Array.Fill(owners, -1);
        for (int type = 0; type < Program.Meta.Types.Length; type++)
        {
            var definition = Program.Meta.Types[type];
            for (int k = 0; k < definition.FieldCount; k++)
            {
                int field = definition.FieldStart + k;
                if (field >= 0 && field < owners.Length && owners[field] < 0) owners[field] = type;
            }
        }
        return owners;
    }

    private Dictionary<string, int> BuildLiteralIndices()
    {
        var indices = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < Program.Meta.StringLiterals.Length; i++) indices.TryAdd(Program.Meta.GetStringLiteral(i), i);
        return indices;
    }

    private Dictionary<string, int> BuildTypeIndexes()
    {
        var indexes = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < Program.TypeTable.Count; i++) indexes.TryAdd(Program.TypeTable.Name(i, full: true), i);
        return indexes;
    }

    private Dictionary<string, Symbol> BuildExports()
    {
        var exports = new Dictionary<string, Symbol>(StringComparer.Ordinal);
        foreach (var export in _image.Exports) exports.TryAdd(export.Name, export);
        return exports;
    }

    private Result<int> DetectStaticFields()
    {
        var export = _image.Exports.FirstOrDefault(symbol => symbol.Name == StaticFieldDataExport);
        if (export is null || export.Size is 0 or > 64) return Result<int>.Fail("static field data export not found");
        if (_image.ReadAt(export.Addr, (int)export.Size) is not { } memory) return Result<int>.Fail("static field data export is not readable");
        var words = new List<uint>();
        for (int i = 0; i + 4 <= memory.Length; i += 4) words.Add(BinaryPrimitives.ReadUInt32LittleEndian(memory.Span[i..]));
        return ClassLayoutProbe.StaticFieldsOffset(words) is { } offset
            ? Result<int>.Ok(offset)
            : Result<int>.Fail("static field data export has an unknown shape");
    }
}
