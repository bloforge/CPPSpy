using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class FieldOffsetJsonTests
{
    private const ulong Data = 0x1000;

    [Fact]
    public void InstanceFieldCarriesItsOffset()
    {
        using var document = JsonDocument.Parse(FieldOffsetJson.Build(Program()));

        var type = Assert.Single(document.RootElement.GetProperty("types").EnumerateArray());
        var health = type.GetProperty("fields")[0];
        Assert.Equal("Game.Player", type.GetProperty("name").GetString());
        Assert.Equal("Assembly-CSharp.dll", type.GetProperty("assembly").GetString());
        Assert.Equal("health", health.GetProperty("name").GetString());
        Assert.Equal("int", health.GetProperty("type").GetString());
        Assert.Equal(0x10, health.GetProperty("offset").GetInt32());
        Assert.False(health.GetProperty("static").GetBoolean());
    }

    [Fact]
    public void StaticFieldIsMarkedStatic()
    {
        using var document = JsonDocument.Parse(FieldOffsetJson.Build(Program()));

        var count = document.RootElement.GetProperty("types")[0].GetProperty("fields")[1];
        Assert.Equal("count", count.GetProperty("name").GetString());
        Assert.True(count.GetProperty("static").GetBoolean());
        Assert.False(count.GetProperty("const").GetBoolean());
    }

    [Fact]
    public void InstanceSizeComesFromTheModel()
    {
        var program = Program();
        using var document = JsonDocument.Parse(FieldOffsetJson.Build(program, new Il2CppModel(program)));

        Assert.Equal(0x14, document.RootElement.GetProperty("types")[0].GetProperty("instanceSize").GetInt32());
    }

    [Fact]
    public void InstanceSizeIsLeftOutWithoutAModel()
    {
        using var document = JsonDocument.Parse(FieldOffsetJson.Build(Program()));

        Assert.False(document.RootElement.GetProperty("types")[0].TryGetProperty("instanceSize", out _));
    }

    private static Il2CppProgram Program()
    {
        var raw = new byte[0x200];
        var span = raw.AsSpan();
        for (int i = 0; i < 3; i++) BinaryPrimitives.WriteUInt64LittleEndian(span[(i * 8)..], Data + 0x40 + (ulong)i * 0x10);
        WriteType(span[0x40..], 0, 0x0006, Et.I4);
        WriteType(span[0x50..], 0, 0x0016, Et.I4);
        WriteType(span[0x60..], 0, 0, Et.Class);
        BinaryPrimitives.WriteUInt64LittleEndian(span[0x100..], Data + 0x110);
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

        var strings = Encoding.UTF8.GetBytes("\0Player\0Game\0health\0count\0Assembly-CSharp.dll\0");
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
            Fields = [new FieldDef(13, 0, 0x04000001), new FieldDef(20, 1, 0x04000002)],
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
            Images = [new ImageDef(26, 0, 0, 1, 0, 0, -1, 0, 0, 0)],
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
