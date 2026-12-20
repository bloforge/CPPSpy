using CppSpy.Core.Analysis;
using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class HookTranslatorTests
{
    private const ulong Base = 0x10000;

    [Fact]
    public void RemapsTheTypePrefixOfAMemberKey() =>
        Assert.Equal("Game.Hero::moveSpeed", HookTranslator.RemapKey("Game.Player::moveSpeed", "Game.Player", "Game.Hero"));

    [Fact]
    public void RemapKeyRefusesAKeyOfAnotherType() =>
        Assert.Equal("", HookTranslator.RemapKey("Game.Enemy::moveSpeed", "Game.Player", "Game.Hero"));

    [Fact]
    public void TranslatesAMethodThroughTheMatch()
    {
        var program = Program();
        var match = new BuildMatch(new Dictionary<int, int> { [0] = 0 }, new Dictionary<int, string> { [0] = "name" }, [new MethodMatch(0, 1, "name")], 1, 3);
        var translator = new HookTranslator(program, program, match);

        var result = translator.Translate(new HookPackEntry(HookKind.Method, "Game.Player::Jump()", "Jump", "return 1"));

        Assert.True(result.IsOk);
        Assert.Equal("Game.Player::Move()", result.Value!.Key);
        Assert.Equal("return 1", result.Value.Input);
    }

    [Theory]
    [InlineData(HookKind.Scale)]
    [InlineData(HookKind.Argument)]
    [InlineData(HookKind.CSharp)]
    public void TranslatesGeneratedMethodHooks(HookKind kind)
    {
        var program = Program();
        var match = new BuildMatch(new Dictionary<int, int> { [0] = 0, [1] = 0 }, new Dictionary<int, string> { [0] = "name" }, [new MethodMatch(0, 1, "name"), new MethodMatch(0, 2, "name")], 1, 3);
        var translator = new HookTranslator(program, program, match);

        var result = translator.Translate(new HookPackEntry(kind, "Game.Player::Jump()", "Jump", "2"));

        Assert.True(result.IsOk);
        Assert.Equal("Game.Player::Move()", result.Value!.Key);
    }

    [Fact]
    public void ReportsAMethodWithoutAMatch()
    {
        var program = Program();
        var match = new BuildMatch(new Dictionary<int, int> { [0] = 0 }, new Dictionary<int, string> { [0] = "name" }, [], 1, 3);
        var translator = new HookTranslator(program, program, match);

        var result = translator.Translate(new HookPackEntry(HookKind.Method, "Game.Player::Jump()", "Jump", "return 1"));

        Assert.False(result.IsOk);
        Assert.Equal("the method has no match in this build", result.Error);
    }

    [Fact]
    public void TranslatesAFieldThroughItsClass()
    {
        var program = Program();
        var match = new BuildMatch(new Dictionary<int, int> { [0] = 0 }, new Dictionary<int, string> { [0] = "name" }, [], 1, 3);
        var translator = new HookTranslator(program, program, match);

        var result = translator.Translate(new HookPackEntry(HookKind.Field, "Game.Player::moveSpeed", "moveSpeed", "1.5"));

        Assert.True(result.IsOk);
        Assert.Equal("Game.Player::moveSpeed", result.Value!.Key);
    }

    [Fact]
    public void LeavesStringAndCodeHooksUntranslated()
    {
        var program = Program();
        var match = new BuildMatch(new Dictionary<int, int>(), new Dictionary<int, string>(), [], 1, 3);
        var translator = new HookTranslator(program, program, match);

        Assert.False(translator.Translate(new HookPackEntry(HookKind.Literal, "Jump pressed", "text", "x")).IsOk);
        Assert.False(translator.Translate(new HookPackEntry(HookKind.Code, "Game.Player::Jump()", "Jump", "")).IsOk);
    }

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
