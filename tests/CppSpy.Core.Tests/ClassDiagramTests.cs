using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ClassDiagramTests
{
    private const ulong Data = 0x1000;

    [Fact]
    public void MermaidHasInheritanceInterfaceAndFieldEdges()
    {
        string text = ClassDiagram.Mermaid(Program(), "Game");

        Assert.StartsWith("---", text);
        Assert.Contains("classDiagram", text);
        Assert.Contains("  Game_Entity <|-- Game_Player", text);
        Assert.Contains("  Game_IDamageable <|.. Game_Player", text);
        Assert.Contains("  Game_Player --> Game_Weapon : weapon", text);
        Assert.Contains("<<interface>>", text);
        Assert.Contains("+Weapon weapon", text);
        Assert.Contains("+Tick() void", text);
    }

    [Fact]
    public void DotHasInheritanceInterfaceAndFieldEdges()
    {
        string text = ClassDiagram.Dot(Program(), "Game");

        Assert.StartsWith("digraph ClassDiagram {", text);
        Assert.Contains("  Game_Player -> Game_Entity [arrowhead=empty];", text);
        Assert.Contains("  Game_Player -> Game_IDamageable [arrowhead=empty, style=dashed];", text);
        Assert.Contains("  Game_Player -> Game_Weapon [arrowhead=vee, style=dotted, label=\"weapon\"];", text);
        Assert.Contains("\\<\\<interface\\>\\>", text);
        Assert.EndsWith("}", text.TrimEnd());
    }

    [Fact]
    public void GenericAndCompilerGeneratedNamesAreSanitized()
    {
        string mermaid = ClassDiagram.Mermaid(Program(), "Game");
        string dot = ClassDiagram.Dot(Program(), "Game");

        Assert.Contains("class Game_Box_T_[\"Game.Box~T~\"]", mermaid);
        Assert.Contains("class Game_Player___c[\"Game.Player.~~c\"]", mermaid);
        Assert.Contains("Game_Box_T_ [label=\"{Game.Box\\<T\\>|", dot);
        Assert.Contains("Game_Player___c [label=\"{Game.Player.\\<\\>c|", dot);
        foreach (string line in mermaid.Split('\n').Where(l => l.StartsWith("  class ", StringComparison.Ordinal)))
            Assert.DoesNotContain('<', line.Split('[')[0]);
    }

    [Fact]
    public void OtherNamespacesAreLeftOutUnlessAllAreAsked()
    {
        var program = Program();

        Assert.DoesNotContain("Other_Thing", ClassDiagram.Mermaid(program, "Game"));
        Assert.Contains("Other_Thing", ClassDiagram.Mermaid(program, null));
        Assert.Equal(new[] { "Game", "Other" }, ClassDiagram.Namespaces(program));
    }

    [Fact]
    public void CancelledTokenStopsTheExport()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();

        Assert.Throws<OperationCanceledException>(() => ClassDiagram.Dot(Program(), null, cancel.Token));
    }

    private static Il2CppProgram Program()
    {
        var strings = new StringTable();
        int game = strings.Add("Game"), other = strings.Add("Other");
        string[] names = { "Entity", "IDamageable", "Player", "Weapon", "Box`1", "<>c", "Thing" };
        int[] nameIndexes = names.Select(strings.Add).ToArray();
        int weapon = strings.Add("weapon"), tick = strings.Add("Tick"), parameter = strings.Add("T"), image = strings.Add("Assembly-CSharp.dll");

        var raw = new byte[0x200];
        var span = raw.AsSpan();
        byte[] codes = { Et.Class, Et.Class, Et.Class, Et.Void };
        ulong[] targets = { 0, 1, 3, 0 };
        for (int i = 0; i < codes.Length; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(span[(i * 8)..], Data + 0x40 + (ulong)i * 0x10);
            BinaryPrimitives.WriteUInt64LittleEndian(span[(0x40 + i * 0x10)..], targets[i]);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(0x48 + i * 0x10)..], 0x0006u | ((uint)codes[i] << 16));
        }

        var definitions = new[]
        {
            Def(nameIndexes[0], game, parent: -1, flags: 0x1, methodStart: 0, methodCount: 1),
            Def(nameIndexes[1], game, parent: -1, flags: 0xA1),
            Def(nameIndexes[2], game, parent: 0, flags: 0x1, fieldCount: 1, interfacesCount: 1, nestedCount: 1),
            Def(nameIndexes[3], game, parent: -1, flags: 0x1),
            Def(nameIndexes[4], game, parent: -1, flags: 0x1, genericContainer: 0),
            Def(nameIndexes[5], 0, parent: -1, flags: 0x103),
            Def(nameIndexes[6], other, parent: -1, flags: 0x1),
        };

        var image0 = new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = new[] { new Section(".data", Data, 0, (ulong)raw.Length, "PROGBITS", "WA") },
            Segments = new[] { new Segment("LOAD", Data, 0, (ulong)raw.Length, (ulong)raw.Length, "RW") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Functions = new List<Function>(),
        };
        var tickMethod = new MethodDef(tick, 0, 3, 0, 0, -1, 0x06000001, 0x0046, 0, 0, 0);
        var metadata = new Il2CppMetadata
        {
            Version = 29,
            Data = strings.Bytes(),
            StringOffset = 0,
            StringSize = strings.Bytes().Length,
            StringLiteralDataOffset = 0,
            DefaultDataOffset = 0,
            DefaultDataSize = 0,
            Types = definitions,
            Methods = [tickMethod],
            Fields = [new FieldDef(weapon, 2, 0x04000001)],
            Parameters = [],
            Properties = [],
            Events = [],
            GenericContainers = [new GenericContainerDef(4, 1, 0, 0)],
            GenericParams = [new GenericParamDef(0, parameter, 0, 0, 0, 0)],
            GenericConstraints = [],
            NestedTypes = [5],
            Interfaces = [1],
            VtableMethods = [],
            InterfaceOffsets = [],
            Images = [new ImageDef(image, 0, 0, (uint)definitions.Length, 0, 0, -1, 0, 0, 0)],
            Assemblies = [],
            FieldDefaults = [],
            ParamDefaults = [],
            StringLiterals = [],
            FieldRefs = [],
        };
        var registration = new Il2CppRegistration { Types = Data, TypesCount = codes.Length, Modules = [] };
        var reader = new PtrReader(image0);
        var types = new TypeInfo[definitions.Length];
        for (int i = 0; i < types.Length; i++)
            types[i] = new TypeInfo { Index = i, RawName = names[i], Namespace = i == 6 ? "Other" : "Game", ImageIndex = 0, Def = definitions[i] };
        types[5].DeclaringIndex = 2;
        types[2].Nested.Add(5);
        return new Il2CppProgram
        {
            Image = image0,
            Meta = metadata,
            Reg = registration,
            Rd = reader,
            TypeTable = new TypeTable(reader, registration, metadata),
            Images = [new ImageInfo { Index = 0, Name = "Assembly-CSharp.dll", FirstType = 0, TypeCount = types.Length }],
            Types = types,
            Methods = [new MethodInfo { Index = 0, TypeIndex = 0, Name = "Tick", Def = tickMethod }],
        };
    }

    private static TypeDef Def(int name, int ns, int parent, uint flags, int methodStart = 0, ushort methodCount = 0, ushort fieldCount = 0,
                               ushort interfacesCount = 0, ushort nestedCount = 0, int genericContainer = -1) =>
        new(name, ns, 0, -1, parent, -1, genericContainer, flags, 0, methodStart, 0, 0, 0, 0, 0, 0,
            methodCount, 0, fieldCount, 0, nestedCount, 0, interfacesCount, 0, 0, 0x02000000);

    private sealed class StringTable
    {
        private readonly List<byte> _bytes = new() { 0 };

        public int Add(string text)
        {
            int offset = _bytes.Count;
            _bytes.AddRange(Encoding.UTF8.GetBytes(text));
            _bytes.Add(0);
            return offset;
        }

        public byte[] Bytes() => _bytes.ToArray();
    }
}
