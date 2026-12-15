using System.Text;
using CppSpy.Core.Cli;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class InfoFindRunnerTests
{
    private const ulong Base = 0x10000;

    [Fact]
    public void FindsEveryKindSortedOrdinally()
    {
        var lines = FindRunner.Lines(Program(), Pattern("jump*"));

        Assert.Equal(["field\tGame.Player.jumpHeight", "method\tGame.Player.Jump()\t0x200", "string\t\"Jump pressed\""], lines);
    }

    [Fact]
    public void QualifiedPatternMatchesTypeAndMember() =>
        Assert.Equal(["method\tGame.Player.Move()\t0x100"], FindRunner.Lines(Program(), Pattern("*Player.Move")));

    [Fact]
    public void MethodWithoutCodeHasNoRva() => Assert.Equal(["method\tGame.Player.Idle()"], FindRunner.Lines(Program(), Pattern("Idle"), "method"));

    [Fact]
    public void KindLimitsTheSearch() => Assert.Equal(["type\tGame.Player"], FindRunner.Lines(Program(), Pattern("Play*"), "type"));

    [Fact]
    public void NoMatchGivesNoLines() => Assert.Empty(FindRunner.Lines(Program(), Pattern("Crouch")));

    [Fact]
    public void InfoListsTheMetadataCounts()
    {
        var lines = InfoRunner.Lines(Program().Image, "libil2cpp.so");

        Assert.Contains("il2cpp:           yes", lines);
        Assert.Contains("metadata version: 29", lines);
        Assert.Contains("methods:          3", lines);
        Assert.Contains("fields:           2", lines);
        Assert.Contains("string literals:  1", lines);
    }

    [Fact]
    public void InfoWithoutIl2CppSkipsTheMetadataCounts()
    {
        var image = Image("libgame.so");
        var lines = InfoRunner.Lines(image, "libgame.so");

        Assert.Contains("il2cpp:       no", lines);
        Assert.DoesNotContain(lines, line => line.StartsWith("metadata version", StringComparison.Ordinal));
    }

    private static NamePattern Pattern(string text) => NamePattern.Parse(text).Value!;

    private static BinaryImage Image(string path = "libil2cpp.so")
    {
        var image = new BinaryImage
        {
            Path = path,
            BaseAddr = Base,
            Sections = Array.Empty<Section>(),
            Segments = Array.Empty<Segment>(),
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = new byte[0x10],
        };
        image.Functions = new List<Function> { new() { Addr = Base + 0x100, Size = 32, Name = "sub_10100" } };
        return image;
    }

    private static Il2CppProgram Program()
    {
        var strings = new MemoryStream();
        int Add(string text)
        {
            int offset = (int)strings.Length;
            strings.Write(Encoding.UTF8.GetBytes(text + "\0"));
            return offset;
        }
        int imageName = Add("Assembly-CSharp.dll");
        int typeName = Add("Player");
        int namespaceName = Add("Game");
        int jump = Add("Jump");
        int move = Add("Move");
        int idle = Add("Idle");
        int jumpHeight = Add("jumpHeight");
        int moveSpeed = Add("moveSpeed");
        int literals = (int)strings.Length;
        strings.Write(Encoding.UTF8.GetBytes("Jump pressed"));
        var data = strings.ToArray();

        var methods = new[]
        {
            new MethodDef(jump, 0, -1, 0, 0, -1, 0x06000001, 0, 0, 0xFFFF, 0),
            new MethodDef(move, 0, -1, 0, 0, -1, 0x06000002, 0, 0, 0xFFFF, 0),
            new MethodDef(idle, 0, -1, 0, 0, -1, 0x06000003, 0, 0, 0xFFFF, 0),
        };
        var type = new TypeDef(typeName, namespaceName, -1, -1, -1, -1, -1, 0, 0, 0, 0, 0, 0, 0, 0, 0, (ushort)methods.Length, 0, 2, 0, 0, 0, 0, 0, 0, 0x02000001);
        var metadata = new Il2CppMetadata
        {
            Version = 29,
            Data = data,
            StringOffset = 0,
            StringSize = literals,
            StringLiteralDataOffset = literals,
            DefaultDataOffset = 0,
            DefaultDataSize = 0,
            Types = [type],
            Methods = methods,
            Fields = [new FieldDef(jumpHeight, 0, 0x04000001), new FieldDef(moveSpeed, 0, 0x04000002)],
            Parameters = [],
            Properties = [],
            Events = [],
            GenericContainers = [],
            GenericParams = [],
            GenericConstraints = [],
            NestedTypes = [],
            Interfaces = [],
            VtableMethods = [],
            InterfaceOffsets = [],
            Images = [new ImageDef(imageName, 0, 0, 1, 0, 0, -1, 0, 0, 0)],
            Assemblies = [],
            FieldDefaults = [],
            ParamDefaults = [],
            StringLiterals = [new StringLiteralDef(12, 0)],
            FieldRefs = [],
        };
        var image = Image();
        var registration = new Il2CppRegistration { Modules = [] };
        var reader = new PtrReader(image);
        var program = new Il2CppProgram
        {
            Image = image,
            Meta = metadata,
            Reg = registration,
            Rd = reader,
            TypeTable = new TypeTable(reader, registration, metadata),
            Images = [new ImageInfo { Index = 0, Name = "Assembly-CSharp.dll", FirstType = 0, TypeCount = 1 }],
            Types = [new TypeInfo { Index = 0, RawName = "Player", Namespace = "Game", ImageIndex = 0, Def = type }],
            Methods =
            [
                new MethodInfo { Index = 0, TypeIndex = 0, Name = "Jump", Def = methods[0], Address = Base + 0x200 },
                new MethodInfo { Index = 1, TypeIndex = 0, Name = "Move", Def = methods[1], Address = Base + 0x100 },
                new MethodInfo { Index = 2, TypeIndex = 0, Name = "Idle", Def = methods[2] },
            ],
        };
        image.Il2Cpp = program;
        return program;
    }
}
