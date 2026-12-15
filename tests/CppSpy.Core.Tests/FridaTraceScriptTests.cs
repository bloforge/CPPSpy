using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class FridaTraceScriptTests
{
    private const ulong Data = 0x1000;

    [Fact]
    public void HooksEachMethodAtItsRvaWithItsName()
    {
        var program = Program();
        string script = FridaTraceScript.Build(program, program.Methods);

        Assert.Contains("[0x2100, \"Game.Player.Damage\", true, [[\"amount\", \"i32\"], [\"reason\", \"str\"]], \"bool\"],", script, StringComparison.Ordinal);
        Assert.Contains("[0x2200, \"Game.Player.Speed\", false, [[\"scale\", \"f32\"]], \"f32\"],", script, StringComparison.Ordinal);
    }

    [Fact]
    public void MethodsWithoutCodeAreSkipped()
    {
        var program = Program();
        string script = FridaTraceScript.Build(program, program.Methods);

        Assert.DoesNotContain("Game.Player.Idle", script, StringComparison.Ordinal);
        Assert.Contains("// hooks 2 of 2 selected methods with code, capped at 2000", script, StringComparison.Ordinal);
    }

    [Fact]
    public void ScriptWaitsForTheModuleBySoname()
    {
        var program = Program();
        string script = FridaTraceScript.Build(program, program.Methods);

        Assert.Contains("const moduleName = \"libil2cpp.so\";", script, StringComparison.Ordinal);
        Assert.Contains("Process.findModuleByName(moduleName)", script, StringComparison.Ordinal);
        Assert.Contains("module.base.add(rva)", script, StringComparison.Ordinal);
    }

    [Fact]
    public void SelectMatchesClassOrNamespaceAndLeavesOutMethodsWithoutCode()
    {
        var program = Program();

        var byClass = FridaTraceScript.Select(program, NamePattern.Parse("Game.Player").Value!);
        var byNamespace = FridaTraceScript.Select(program, NamePattern.Parse("Game").Value!);
        var none = FridaTraceScript.Select(program, NamePattern.Parse("Other*").Value!);

        Assert.Equal(new[] { "Damage", "Speed" }, byClass.Select(method => method.Name));
        Assert.Equal(2, byNamespace.Count);
        Assert.Empty(none);
    }

    private static Il2CppProgram Program()
    {
        var raw = new byte[0x200];
        var span = raw.AsSpan();
        var codes = new[] { Et.Void, Et.I4, Et.String, Et.R4, Et.Boolean };
        for (int i = 0; i < codes.Length; i++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(span[(i * 8)..], Data + 0x40 + (ulong)i * 0x10);
            BinaryPrimitives.WriteUInt32LittleEndian(span[(0x48 + i * 0x10)..], (uint)codes[i] << 16);
        }

        var image = new BinaryImage
        {
            Path = "base.apk!/lib/arm64-v8a/libil2cpp.so",
            SoName = "libil2cpp.so",
            Sections = new[] { new Section(".data", Data, 0, (ulong)raw.Length, "PROGBITS", "WA") },
            Segments = new[] { new Segment("LOAD", Data, 0, (ulong)raw.Length, (ulong)raw.Length, "RW") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Functions = new List<Function>(),
        };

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
        int damage = Add("Damage");
        int speed = Add("Speed");
        int idle = Add("Idle");
        int amount = Add("amount");
        int reason = Add("reason");
        int scale = Add("scale");
        var data = strings.ToArray();

        var methods = new[]
        {
            new MethodDef(damage, 0, 4, 0, 0, -1, 0x06000001, 0x0006, 0, 0xFFFF, 2),
            new MethodDef(speed, 0, 3, 0, 2, -1, 0x06000002, 0x0016, 0, 0xFFFF, 1),
            new MethodDef(idle, 0, 0, 0, 3, -1, 0x06000003, 0x0006, 0, 0xFFFF, 0),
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
            Types = [type],
            Methods = methods,
            Fields = [],
            Parameters = [new ParamDef(amount, 0x08000001, 1), new ParamDef(reason, 0x08000002, 2), new ParamDef(scale, 0x08000003, 3)],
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
            StringLiterals = [],
            FieldRefs = [],
        };
        var registration = new Il2CppRegistration { Types = Data, TypesCount = codes.Length, Modules = [] };
        var reader = new PtrReader(image);
        return new Il2CppProgram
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
                new MethodInfo { Index = 0, TypeIndex = 0, Name = "Damage", Def = methods[0], Address = Data + 0x2100 },
                new MethodInfo { Index = 1, TypeIndex = 0, Name = "Speed", Def = methods[1], Address = Data + 0x2200 },
                new MethodInfo { Index = 2, TypeIndex = 0, Name = "Idle", Def = methods[2] },
            ],
        };
    }
}
