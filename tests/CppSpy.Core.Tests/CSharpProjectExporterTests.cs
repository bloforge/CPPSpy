using System.Buffers.Binary;
using System.Text;
using System.Xml.Linq;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public sealed class CSharpProjectExporterTests : IDisposable
{
    private const ulong Data = 0x1000;
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-csproj-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    [Fact]
    public void EachImageGetsAnSdkStyleProject()
    {
        Export();

        var project = XDocument.Load(Path.Combine(_folder, "Game", "Game.csproj")).Root!;
        Assert.Equal("Microsoft.NET.Sdk", project.Attribute("Sdk")!.Value);
        Assert.Equal("netstandard2.1", project.Descendants("TargetFramework").Single().Value);
        Assert.Equal("latest", project.Descendants("LangVersion").Single().Value);
        Assert.Equal("disable", project.Descendants("Nullable").Single().Value);
        Assert.Contains("CS0649", project.Descendants("NoWarn").Single().Value);
        Assert.True(File.Exists(Path.Combine(_folder, "Shared", "Shared.csproj")));
    }

    [Fact]
    public void ReferencingImagePointsAtTheReferencedProject()
    {
        Export();

        var game = XDocument.Load(Path.Combine(_folder, "Game", "Game.csproj")).Root!;
        var shared = XDocument.Load(Path.Combine(_folder, "Shared", "Shared.csproj")).Root!;
        Assert.Equal("..\\Shared\\Shared.csproj", game.Descendants("ProjectReference").Single().Attribute("Include")!.Value);
        Assert.Empty(shared.Descendants("ProjectReference"));
    }

    [Fact]
    public void ScriptsLandUnderNamespaceFolders()
    {
        var result = Export();

        Assert.Equal(2, result.Count);
        Assert.Contains("class Player", File.ReadAllText(Path.Combine(_folder, "Game", "Game", "Player.cs")));
        Assert.Contains("class Item", File.ReadAllText(Path.Combine(_folder, "Shared", "Shared", "Item.cs")));
    }

    [Fact]
    public void SolutionListsBothProjectsWithStableGuids()
    {
        var result = Export();

        string solution = File.ReadAllText(result.SolutionPath);
        string game = "{" + CSharpProjectExporter.StableGuid("Game").ToString().ToUpperInvariant() + "}";
        Assert.Equal(2, result.ProjectCount);
        Assert.Contains("Microsoft Visual Studio Solution File, Format Version 12.00", solution);
        Assert.Contains($"= \"Game\", \"Game\\Game.csproj\", \"{game}\"", solution);
        Assert.Contains("= \"Shared\", \"Shared\\Shared.csproj\", ", solution);
        Assert.Contains($"{game}.Release|Any CPU.Build.0 = Release|Any CPU", solution);
        Assert.Equal(CSharpProjectExporter.StableGuid("Game"), CSharpProjectExporter.StableGuid("Game"));
        Assert.NotEqual(CSharpProjectExporter.StableGuid("Game"), CSharpProjectExporter.StableGuid("Shared"));
    }

    [Fact]
    public void EmptySelectionIsRefused()
    {
        var program = Program();
        var result = CSharpProjectExporter.Export(program, new MethodDecompiler(program), [], _folder, includeBodies: false);

        Assert.False(result.IsOk);
    }

    private CSharpProjectExportResult Export()
    {
        var program = Program();
        var result = CSharpProjectExporter.Export(program, new MethodDecompiler(program), [0, 1], _folder, includeBodies: false);
        Assert.True(result.IsOk, result.Error);
        Assert.Empty(result.Value!.Errors);
        return result.Value!;
    }

    private static Il2CppProgram Program()
    {
        var raw = new byte[0x200];
        var span = raw.AsSpan();
        for (int i = 0; i < 4; i++) BinaryPrimitives.WriteUInt64LittleEndian(span[(i * 8)..], Data + 0x40 + (ulong)i * 0x10);
        WriteType(span[0x40..], 0, 0, Et.I4);
        WriteType(span[0x50..], 1, 0x0006, Et.Class);
        WriteType(span[0x60..], 0, 0, Et.Class);
        WriteType(span[0x70..], 1, 0, Et.Class);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0x100..], Data + 0x110);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0x108..], Data + 0x118);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x110..], 0x10);

        var image = new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = new[] { new Section(".data", Data, 0, (ulong)raw.Length, "PROGBITS", "WA") },
            Segments = new[] { new Segment("LOAD", Data, 0, (ulong)raw.Length, (ulong)raw.Length, "RW") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Functions = new List<Function>(),
        };

        var strings = Encoding.UTF8.GetBytes("\0Player\0Game\0item\0Item\0Shared\0Game.dll\0Shared.dll\0");
        var player = new TypeDef(1, 8, 2, -1, -1, -1, -1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0x02000002);
        var item = new TypeDef(18, 23, 3, -1, -1, -1, -1, 1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x02000003);
        var metadata = new Il2CppMetadata
        {
            Version = 29,
            Data = strings,
            StringOffset = 0,
            StringSize = strings.Length,
            StringLiteralDataOffset = 0,
            DefaultDataOffset = 0,
            DefaultDataSize = 0,
            Types = [player, item],
            Methods = [],
            Fields = [new FieldDef(13, 1, 0x04000001)],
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
            Images = [new ImageDef(30, 0, 0, 1, 0, 0, -1, 0, 0, 0), new ImageDef(39, 1, 1, 1, 0, 0, -1, 0, 0, 0)],
            Assemblies = [],
            FieldDefaults = [],
            ParamDefaults = [],
            StringLiterals = [],
            FieldRefs = [],
        };
        var registration = new Il2CppRegistration { Types = Data, TypesCount = 4, FieldOffsets = Data + 0x100, FieldOffsetsCount = 2, Modules = [] };
        var reader = new PtrReader(image);
        return new Il2CppProgram
        {
            Image = image,
            Meta = metadata,
            Reg = registration,
            Rd = reader,
            TypeTable = new TypeTable(reader, registration, metadata),
            Images =
            [
                new ImageInfo { Index = 0, Name = "Game.dll", FirstType = 0, TypeCount = 1 },
                new ImageInfo { Index = 1, Name = "Shared.dll", FirstType = 1, TypeCount = 1 },
            ],
            Types =
            [
                new TypeInfo { Index = 0, RawName = "Player", Namespace = "Game", ImageIndex = 0, Def = player },
                new TypeInfo { Index = 1, RawName = "Item", Namespace = "Shared", ImageIndex = 1, Def = item },
            ],
            Methods = [],
        };
    }

    private static void WriteType(Span<byte> span, ulong data, ushort attributes, byte code)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(span, data);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], attributes | ((uint)code << 16));
    }
}
