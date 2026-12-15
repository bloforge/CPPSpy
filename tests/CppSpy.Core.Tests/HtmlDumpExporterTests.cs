using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class HtmlDumpExporterTests
{
    private const ulong Data = 0x1000;

    [Fact]
    public void IndexListsTheNamespaceAndSearchData()
    {
        string folder = Folder();
        try
        {
            HtmlDumpExporter.Write(Program(), folder);

            string index = File.ReadAllText(Path.Combine(folder, "index.html"));
            Assert.Contains("Assembly-CSharp.dll", index);
            Assert.Contains("<a href=\"ns0.html\">Game</a>", index);
            Assert.Contains("ns0.html#t0", index);
            Assert.DoesNotContain("http", index);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void TypePageEscapesNamesAndShowsOffsets()
    {
        string folder = Folder();
        try
        {
            HtmlDumpExporter.Write(Program(), folder);

            string page = File.ReadAllText(Path.Combine(folder, "ns0.html"));
            Assert.Contains("id=\"t0\"", page);
            Assert.Contains("&lt;health&gt;k__BackingField", page);
            Assert.DoesNotContain("<health>", page);
            Assert.Contains("0x10", page);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void FieldOfADefinedTypeLinksToIt()
    {
        string folder = Folder();
        try
        {
            HtmlDumpExporter.Write(Program(), folder);

            Assert.Contains("<a href=\"ns0.html#t0\">Game.Player</a>", File.ReadAllText(Path.Combine(folder, "ns0.html")));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static string Folder() => Path.Combine(Path.GetTempPath(), "cppspy-html-" + Guid.NewGuid().ToString("N"));

    private static Il2CppProgram Program()
    {
        var raw = new byte[0x200];
        var span = raw.AsSpan();
        for (int i = 0; i < 3; i++) BinaryPrimitives.WriteUInt64LittleEndian(span[(i * 8)..], Data + 0x40 + (ulong)i * 0x10);
        WriteType(span[0x40..], 0, 0x0006, Et.I4);
        WriteType(span[0x50..], 0, 0x0016, Et.I4);
        WriteType(span[0x60..], 0, 0x0006, Et.Class);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0x100..], Data + 0x110);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x110..], 0x10);
        BinaryPrimitives.WriteInt32LittleEndian(span[0x114..], 0x18);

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

        var strings = Encoding.UTF8.GetBytes("\0Player\0Game\0<health>k__BackingField\0self\0Assembly-CSharp.dll\0");
        var definition = new TypeDef(1, 8, 2, -1, -1, -1, -1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0, 0x02000002);
        var metadata = new Il2CppMetadata
        {
            Version = 29,
            Data = strings,
            StringOffset = 0,
            StringSize = strings.Length,
            StringLiteralDataOffset = 0,
            DefaultDataOffset = 0,
            DefaultDataSize = 0,
            Types = [definition],
            Methods = [],
            Fields = [new FieldDef(13, 0, 0x04000001), new FieldDef(37, 2, 0x04000002)],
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
            Images = [new ImageDef(42, 0, 0, 1, 0, 0, -1, 0, 0, 0)],
            Assemblies = [],
            FieldDefaults = [],
            ParamDefaults = [],
            StringLiterals = [],
            FieldRefs = [],
        };
        var registration = new Il2CppRegistration { Types = Data, TypesCount = 3, FieldOffsets = Data + 0x100, FieldOffsetsCount = 1, Modules = [] };
        var reader = new PtrReader(image);
        return new Il2CppProgram
        {
            Image = image,
            Meta = metadata,
            Reg = registration,
            Rd = reader,
            TypeTable = new TypeTable(reader, registration, metadata),
            Images = [new ImageInfo { Index = 0, Name = "Assembly-CSharp.dll", FirstType = 0, TypeCount = 1 }],
            Types = [new TypeInfo { Index = 0, RawName = "Player", Namespace = "Game", ImageIndex = 0, Def = definition }],
            Methods = [],
        };
    }

    private static void WriteType(Span<byte> span, ulong data, ushort attributes, byte code)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(span, data);
        BinaryPrimitives.WriteUInt32LittleEndian(span[8..], attributes | ((uint)code << 16));
    }
}
