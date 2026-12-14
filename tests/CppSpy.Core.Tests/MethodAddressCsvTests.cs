using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class MethodAddressCsvTests
{
    private const ulong Base = 0x10000;

    [Fact]
    public void HeaderNamesEveryColumn()
    {
        string csv = MethodAddressCsv.Build(Program());

        Assert.StartsWith("assembly,namespace,class,method,parameters,rva,address,size\r\n", csv, StringComparison.Ordinal);
    }

    [Fact]
    public void RowHasRvaAddressAndFunctionSize()
    {
        var lines = Lines(MethodAddressCsv.Build(Program()));

        Assert.Equal("Assembly-CSharp.dll,Game,Player,Move,(),0x100,0x10100,32", lines[1]);
    }

    [Fact]
    public void RowsAreSortedByRvaAndMethodsWithoutCodeAreLeftOut()
    {
        var lines = Lines(MethodAddressCsv.Build(Program()));

        Assert.Equal(3, lines.Length);
        Assert.Equal("Assembly-CSharp.dll,Game,Player,Jump,(),0x200,0x10200,", lines[2]);
    }

    private static string[] Lines(string csv) => csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

    private static Il2CppProgram Program()
    {
        var strings = new MemoryStream();
        int Add(string text)
        {
            int offset = (int)strings.Length;
            var bytes = Encoding.UTF8.GetBytes(text + "\0");
            strings.Write(bytes);
            return offset;
        }
        int imageName = Add("Assembly-CSharp.dll");
        int typeName = Add("Player");
        int namespaceName = Add("Game");
        int jump = Add("Jump");
        int move = Add("Move");
        int idle = Add("Idle");
        var data = strings.ToArray();

        var methods = new[]
        {
            new MethodDef(jump, 0, -1, 0, 0, -1, 0x06000001, 0, 0, 0xFFFF, 0),
            new MethodDef(move, 0, -1, 0, 0, -1, 0x06000002, 0, 0, 0xFFFF, 0),
            new MethodDef(idle, 0, -1, 0, 0, -1, 0x06000003, 0, 0, 0xFFFF, 0),
        };
        var type = new TypeDef(typeName, namespaceName, -1, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, (ushort)methods.Length, 0, 0, 0, 0, 0, 0, 0, 0, 0x02000001);
        var metadata = new Il2CppMetadata
        {
            Version = 29,
            Data = data,
            StringOffset = 0,
            StringSize = data.Length,
            StringLiteralDataOffset = 0,
            DefaultDataOffset = 0,
            DefaultDataSize = 0,
            Types = new[] { type },
            Methods = methods,
            Fields = Array.Empty<FieldDef>(),
            Parameters = Array.Empty<ParamDef>(),
            Properties = Array.Empty<PropertyDef>(),
            Events = Array.Empty<EventDef>(),
            GenericContainers = Array.Empty<GenericContainerDef>(),
            GenericParams = Array.Empty<GenericParamDef>(),
            GenericConstraints = Array.Empty<int>(),
            NestedTypes = Array.Empty<int>(),
            Interfaces = Array.Empty<int>(),
            VtableMethods = Array.Empty<uint>(),
            InterfaceOffsets = Array.Empty<InterfaceOffsetPair>(),
            Images = new[] { new ImageDef(imageName, 0, 0, 1, 0, 0, -1, 0, 0, 0) },
            Assemblies = Array.Empty<AssemblyDef>(),
            FieldDefaults = Array.Empty<FieldDefault>(),
            ParamDefaults = Array.Empty<ParamDefault>(),
            StringLiterals = Array.Empty<StringLiteralDef>(),
            FieldRefs = Array.Empty<FieldRef>(),
        };
        var image = new BinaryImage
        {
            Path = "libil2cpp.so",
            BaseAddr = Base,
            Sections = Array.Empty<Section>(),
            Segments = Array.Empty<Segment>(),
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = new byte[0x10],
        };
        image.Functions = new List<Function> { new() { Addr = Base + 0x100, Size = 32, Name = "sub_10100" } };
        var registration = new Il2CppRegistration { Modules = Array.Empty<CodeGenModule>() };
        var reader = new PtrReader(image);
        var typeInfo = new TypeInfo { Index = 0, RawName = "Player", Namespace = "Game", ImageIndex = 0, Def = type };
        return new Il2CppProgram
        {
            Image = image,
            Meta = metadata,
            Reg = registration,
            Rd = reader,
            TypeTable = new TypeTable(reader, registration, metadata),
            Images = new[] { new ImageInfo { Index = 0, Name = "Assembly-CSharp.dll", FirstType = 0, TypeCount = 1 } },
            Types = new[] { typeInfo },
            Methods = new[]
            {
                new MethodInfo { Index = 0, TypeIndex = 0, Name = "Jump", Def = methods[0], Address = Base + 0x200 },
                new MethodInfo { Index = 1, TypeIndex = 0, Name = "Move", Def = methods[1], Address = Base + 0x100 },
                new MethodInfo { Index = 2, TypeIndex = 0, Name = "Idle", Def = methods[2] },
            },
        };
    }
}
