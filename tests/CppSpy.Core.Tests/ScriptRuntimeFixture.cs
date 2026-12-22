using System.Text;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Runtime;

namespace CppSpy.Core.Tests;

internal sealed class ScriptRuntimeFixture
{
    public const ulong ExportCode = 0x1200;
    public const ulong HelperCode = 0x1300;
    public const ulong VirtualCode = 0x1400;
    public const ulong RunCode = 0x2000;
    public const ulong Initializer = 0x2400;
    public const ulong Slots = 0x4000;
    public const ulong TypesTable = 0x5000;
    public const ulong FieldOffsetsTable = 0x5800;
    public const ulong TypeBlocks = 0x6000;
    public const ulong OffsetArrays = 0x7000;
    public const int Size = 0x8000;

    public const int ClassEnumerator = 0, ClassInterface = 1, ClassBox = 2, ClassImplementer = 3, ClassNested = 4;
    public const int MethodRun = 0, MethodVirt = 1, MethodAct = 2, MethodRunOverload = 3, MethodBoxRun = 4;
    public const int FieldX = 0, FieldConst = 1, FieldV = 2, FieldStatic = 3;

    public const int BlockClassEnumerator = 0, BlockClassInterface = 1, BlockInt = 2, BlockConstInt = 3, BlockDouble = 4, BlockClassImplementer = 5, BlockStaticInt = 6, BlockClassNested = 7;

    private readonly byte[] _raw = new byte[Size];
    private readonly List<Symbol> _exports = new();
    private readonly List<Symbol> _imports = new();
    private readonly List<(ulong Block, uint Code, ushort Attrs, ulong Data)> _blocks = new();

    public ScriptRuntimeFixture()
    {
        Image = new BinaryImage
        {
            Path = "libil2cpp.so",
            BaseAddr = 0,
            Sections =
            [
                new Section(".text", 0x1000, 0x1000, 0x1000, "PROGBITS", "AX"),
                new Section(".data", Slots, Slots, 0x1000, "PROGBITS", "WA"),
            ],
            Segments = [new Segment("LOAD", 0, 0, Size, Size, "RWX")],
            Imports = _imports,
            Exports = _exports,
            Raw = _raw,
        };
        Put32(ExportCode, 0xF9404C00u);
        Put32(ExportCode + 4, 0xD65F03C0u);
        Put32(HelperCode, 0xD65F03C0u);
        ReplaceVirtualCode(
            ArmWords.AddLsl4(8, 8, 9),
            ArmWords.AddImm(8, 8, 0x138),
            ArmWords.Branch(VirtualCode + 8, VirtualCode + 0x14),
            ArmWords.Ret,
            ArmWords.Ret,
            ArmWords.LdrX(20, 8, 8));
        ReplaceRunCode(initializations: 5);
        AddBlock(Et.Class, 0);
        AddBlock(Et.Class, 1);
        AddBlock(Et.I4, 0);
        AddBlock(Et.I4, 0, 0x40);
        AddBlock(Et.R8, 0);
        AddBlock(Et.Class, 3);
        AddBlock(Et.I4, 0, 0x10);
        AddBlock(Et.Class, 4);
    }

    public BinaryImage Image { get; }

    public Il2CppMetadata Meta { get; private set; } = null!;

    public Il2CppProgram Program { get; private set; } = null!;

    public ScriptRuntimeFixture Build()
    {
        var strings = new MemoryStream();
        int Add(string text)
        {
            int offset = (int)strings.Length;
            strings.Write(Encoding.UTF8.GetBytes(text + "\0"));
            return offset;
        }
        int imageName = Add("Assembly-CSharp.dll");
        int enumerator = Add("Enumerator"), ns = Add("Game"), thing = Add("IThing"), box = Add("Box`1"), implementer = Add("Implementer");
        int run = Add("Run"), virt = Add("Virt"), act = Add("Act"), x = Add("x"), constant = Add("K"), v = Add("v");
        int inner = Add("Inner");
        int literalStart = (int)strings.Length;
        strings.Write(Encoding.UTF8.GetBytes("hello"));
        var data = strings.ToArray();

        var methods = new[]
        {
            new MethodDef(run, 0, -1, 0, 0, -1, 0x06000001u, 0, 0, 0xFFFF, 0),
            new MethodDef(virt, 0, -1, 0, 0, -1, 0x06000002u, 0x40, 0, 2, 0),
            new MethodDef(act, 1, -1, 0, 0, -1, 0x06000003u, 0x440, 0, 0, 0),
            new MethodDef(run, 0, -1, 0, 0, -1, 0x06000004u, 0, 0, 0xFFFF, 0),
            new MethodDef(run, 2, -1, 0, 0, -1, 0x06000005u, 0, 0, 0xFFFF, 0),
        };
        var types = new[]
        {
            Def(enumerator, ns, fieldStart: 0, methodStart: 0, methodCount: 2, fieldCount: 2, token: 0x02000001u),
            Def(thing, ns, flags: 0x20, methodStart: 2, methodCount: 1, token: 0x02000002u),
            Def(box, ns, genericContainer: 0, fieldStart: 2, fieldCount: 1, methodStart: 4, methodCount: 1, token: 0x02000003u),
            Def(implementer, ns, fieldStart: 3, fieldCount: 1, interfaceOffsetsStart: 0, interfaceOffsetsCount: 1, token: 0x02000004u),
            Def(inner, ns, token: 0x02000005u) with { DeclaringTypeIndex = ClassEnumerator, ByvalTypeIndex = BlockClassNested },
        };
        var fields = new[]
        {
            new FieldDef(x, BlockInt, 0x04000001u),
            new FieldDef(constant, BlockConstInt, 0x04000002u),
            new FieldDef(v, BlockDouble, 0x04000003u),
            new FieldDef(v, BlockStaticInt, 0x04000004u),
        };
        var pair = new InterfaceOffsetPair((int)BlockClassInterface, 4);
        Meta = new Il2CppMetadata
        {
            Version = 31,
            Data = data,
            StringOffset = 0,
            StringSize = literalStart,
            StringLiteralDataOffset = literalStart,
            DefaultDataOffset = 0,
            DefaultDataSize = 0,
            Types = types,
            Methods = methods,
            Fields = fields,
            Parameters = [],
            Properties = [],
            Events = [],
            GenericContainers = [new GenericContainerDef(2, 1, 0, 0)],
            GenericParams = [],
            GenericConstraints = [],
            NestedTypes = [],
            Interfaces = [],
            VtableMethods = [],
            InterfaceOffsets = [pair],
            Images = [new ImageDef(imageName, 0, 0, (uint)types.Length, 0, 0, -1, 0, 0, 0)],
            Assemblies = [],
            FieldDefaults = [],
            ParamDefaults = [],
            StringLiterals = [new StringLiteralDef(5, 0)],
            FieldRefs = [],
        };
        WriteBlocks();
        WriteOffsets();
        WriteSlots();
        AddExports();

        var reader = new PtrReader(Image);
        var registration = new Il2CppRegistration
        {
            Modules = [],
            Types = TypesTable,
            TypesCount = _blocks.Count,
            FieldOffsets = FieldOffsetsTable,
            FieldOffsetsCount = types.Length,
        };
        var typeInfos = types.Select((definition, i) => new TypeInfo
        {
            Index = i,
            RawName = Meta.GetString(definition.NameIndex),
            Namespace = Meta.GetString(definition.NamespaceIndex),
            DeclaringIndex = definition.DeclaringTypeIndex,
            ImageIndex = 0,
            Def = definition,
        }).ToArray();
        var methodInfos = methods.Select((definition, i) => new MethodInfo
        {
            Index = i,
            TypeIndex = definition.DeclaringType,
            Name = Meta.GetString(definition.NameIndex),
            Def = definition,
            Address = i == MethodRun ? RunCode : 0UL,
        }).ToArray();
        Program = new Il2CppProgram
        {
            Image = Image,
            Meta = Meta,
            Reg = registration,
            Rd = reader,
            TypeTable = new TypeTable(reader, registration, Meta),
            Images = [new ImageInfo { Index = 0, Name = "Assembly-CSharp.dll", FirstType = 0, TypeCount = types.Length }],
            Types = typeInfos,
            Methods = methodInfos,
        };
        return this;
    }

    public Il2CppScriptRuntime Runtime() => new(Program, Image);

    private static TypeDef Def(int name, int ns, uint flags = 0, int genericContainer = -1, int fieldStart = 0, int methodStart = 0, ushort methodCount = 0, ushort fieldCount = 0, int interfaceOffsetsStart = 0, ushort interfaceOffsetsCount = 0, uint token = 0) =>
        new(NameIndex: name, NamespaceIndex: ns, ByvalTypeIndex: -1, DeclaringTypeIndex: -1, ParentIndex: -1, ElementTypeIndex: -1,
            GenericContainerIndex: genericContainer, Flags: flags, FieldStart: fieldStart, MethodStart: methodStart, EventStart: 0, PropertyStart: 0,
            NestedTypesStart: 0, InterfacesStart: 0, VtableStart: 0, InterfaceOffsetsStart: interfaceOffsetsStart,
            MethodCount: methodCount, PropertyCount: 0, FieldCount: fieldCount, EventCount: 0, NestedTypeCount: 0, VtableCount: 0,
            InterfacesCount: 0, InterfaceOffsetsCount: interfaceOffsetsCount, Bitfield: 0, Token: token);

    public void Usage(int slot, Il2CppProgram.UsageKind kind, int index) =>
        Put64(Slots + (ulong)slot * 8, ((ulong)kind << 29) | ((ulong)index << 1) | 1);

    public void RemoveExport(string name) => _exports.RemoveAll(symbol => symbol.Name == name);

    public void Import(string name, ulong pltAddress) => _imports.Add(new Symbol(name, 0, 0, SymbolKind.Function) { PltAddr = pltAddress });

    public void Export(string name, ulong address, ulong size) =>
        _exports.Add(new Symbol(name, address, size, SymbolKind.Function));

    public void Put32(ulong address, uint value) => BitConverter.TryWriteBytes(_raw.AsSpan((int)address, 4), value);

    public void Put64(ulong address, ulong value) => BitConverter.TryWriteBytes(_raw.AsSpan((int)address, 8), value);

    public void ReplaceRunCode(int initializations)
    {
        for (int i = 0; i < 64; i++) Put32(RunCode + (ulong)i * 4, 0);
        ulong at = RunCode;
        for (int i = 0; i < initializations; i++, at += 12)
        {
            Put32(at, 0xD0000000u);
            Put32(at + 4, 0x91000000u);
            Put32(at + 8, 0x94000000u | (uint)((Initializer - at - 8) / 4));
        }
        Put32(at, ArmWords.Ret);
    }

    public void ReplaceVirtualCode(params uint[] words)
    {
        for (int i = 0; i < words.Length; i++) Put32(VirtualCode + (ulong)i * 4, words[i]);
    }

    public void ReplaceExportCode(params uint[] words)
    {
        for (int i = 0; i < words.Length; i++) Put32(ExportCode + (ulong)i * 4, words[i]);
    }

    public void SetFieldOffsets(int typeDef, params int[] offsets)
    {
        ulong array = OffsetArrays + (ulong)typeDef * 0x40;
        Put64(FieldOffsetsTable + (ulong)typeDef * 8, array);
        for (int i = 0; i < offsets.Length; i++) BitConverter.TryWriteBytes(_raw.AsSpan((int)array + i * 4, 4), offsets[i]);
    }

    private void AddBlock(byte code, ulong data, ushort attrs = 0)
    {
        ulong block = TypeBlocks + (ulong)_blocks.Count * 16;
        _blocks.Add((block, code, attrs, data));
    }

    private void WriteBlocks()
    {
        for (int i = 0; i < _blocks.Count; i++)
        {
            var (block, code, attrs, data) = _blocks[i];
            Put64(TypesTable + (ulong)i * 8, block);
            Put64(block, data);
            Put32(block + 8, ((uint)code << 16) | attrs);
        }
    }

    private void WriteOffsets()
    {
        SetFieldOffsets(ClassEnumerator, 16, 0);
    }

    private void WriteSlots()
    {
        Usage(0, Il2CppProgram.UsageKind.MethodDef, MethodRun);
        Usage(1, Il2CppProgram.UsageKind.TypeInfo, BlockClassEnumerator);
        Usage(2, Il2CppProgram.UsageKind.StringLiteral, 0);
        Usage(3, Il2CppProgram.UsageKind.TypeInfo, BlockClassInterface);
    }

    private void AddExports()
    {
        Export("il2cpp_class_get_static_field_data", ExportCode, 8);
        Export("il2cpp_object_new", HelperCode, 4);
        Export("il2cpp_object_get_virtual_method", VirtualCode, 4);
        Export("il2cpp_value_box", Slots, 8);
        Export("il2cpp_domain_get", HelperCode, 4);
        Export("il2cpp_domain_assembly_open", HelperCode, 4);
        Export("il2cpp_assembly_get_image", HelperCode, 4);
        Export("il2cpp_class_from_name", HelperCode, 4);
        Export("il2cpp_class_get_method_from_name", HelperCode, 4);
        Export("il2cpp_resolve_icall", HelperCode, 4);
        Export("il2cpp_class_get_type", HelperCode, 4);
        Export("il2cpp_type_get_object", HelperCode, 4);
        Export("il2cpp_class_from_type", HelperCode, 4);
        Export("il2cpp_class_get_methods", HelperCode, 4);
        Export("il2cpp_method_get_token", HelperCode, 4);
    }
}
