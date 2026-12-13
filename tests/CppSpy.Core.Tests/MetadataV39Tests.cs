using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class MetadataV39Tests
{
    private const int InterfaceOffsetsTable = 18;
    private const int TypeDefinitionsTable = 19;
    private const int GenericContainersTable = 14;
    private const int AssembliesTable = 21;
    private const int StringLiteralTable = 0;
    private const int StringLiteralDataTable = 1;
    private const int StringTable = 2;
    private const int NestedTypesTable = 15;

    [Theory]
    [InlineData(0, 1)]
    [InlineData(255, 1)]
    [InlineData(256, 2)]
    [InlineData(65535, 2)]
    [InlineData(65536, 4)]
    public void IndexWidthMatchesCpp2IlBoundaries(int count, int width)
    {
        Assert.Equal(width, MetadataParserV39.IndexWidth(count));
    }

    [Fact]
    public void StringLiteralLengthRunsToNextLiteralOrEnd()
    {
        var literals = StringLiteralLengths.WithLengths([0, 4, 7], 10);

        Assert.Equal(new uint[] { 4, 3, 3 }, literals.Select(l => l.Length).ToArray());
        Assert.Equal(new int[] { 0, 4, 7 }, literals.Select(l => l.DataIndex).ToArray());
    }

    [Fact]
    public void StringLiteralLengthIgnoresDuplicateStartsAndBadOffsets()
    {
        var literals = StringLiteralLengths.WithLengths([0, 0, 5, -1, 12], 8);

        Assert.Equal(new uint[] { 5, 5, 3, 0, 0 }, literals.Select(l => l.Length).ToArray());
    }

    [Fact]
    public void Version38ReadsAssemblyAfterModuleToken()
    {
        var assembly = Ints(2, 0x11, 0x22, 0, 0, 5, 6, 7, 8, 9, 10, 1, 2, 3, 4).Concat(new byte[8]).ToArray();
        var data = BuildMetadata(38, (AssembliesTable, assembly, 1));

        var result = MetadataParser.Parse(data);

        Assert.True(result.IsOk, result.Error);
        var asm = Assert.Single(result.Value!.Assemblies);
        Assert.Equal(2, asm.ImageIndex);
        Assert.Equal(0x11u, asm.Token);
        Assert.Equal(0, asm.ReferencedAssemblyStart);
        Assert.Equal(5, asm.NameIndex);
        Assert.Equal(6, asm.CultureIndex);
        Assert.Equal(7, asm.PublicKeyIndex);
        Assert.Equal(9, asm.HashLen);
        Assert.Equal(10u, asm.HashFlags);
        Assert.Equal(4, asm.Revision);
    }

    [Fact]
    public void Version104TypeDefinitionUsesOneByteEventPropertyNestedAndInterfaceIndices()
    {
        var record = Concat(
            Ints(3), Ints(4), Bytes(5), Bytes(0xFF), Bytes(6), Bytes(0xFF),
            Ints(0x100001), Ints(0), Ints(0), Bytes(0xFF), Bytes(0xFF), Bytes(0xFF), Bytes(0x00),
            Ints(0), Bytes(0x00), new byte[16], Ints(1), Ints(0x02000001));
        var data = BuildMetadata(104,
            (InterfaceOffsetsTable, Concat(Bytes(0x00), Ints(0)), 1),
            (TypeDefinitionsTable, record, 1));

        var result = MetadataParser.Parse(data);

        Assert.True(result.IsOk, result.Error);
        var type = Assert.Single(result.Value!.Types);
        Assert.Equal(3, type.NameIndex);
        Assert.Equal(4, type.NamespaceIndex);
        Assert.Equal(5, type.ByvalTypeIndex);
        Assert.Equal(-1, type.DeclaringTypeIndex);
        Assert.Equal(6, type.ParentIndex);
        Assert.Equal(-1, type.GenericContainerIndex);
        Assert.Equal(-1, type.EventStart);
        Assert.Equal(-1, type.PropertyStart);
        Assert.Equal(0, type.InterfacesStart);
        Assert.Equal(0, type.InterfaceOffsetsStart);
        Assert.Equal(0x02000001u, type.Token);
        Assert.Contains(result.Value!.Warnings, w => w.Contains("not been tested against a real build"));
    }

    [Fact]
    public void Version105TypeDefinitionMethodStartIsOneByte()
    {
        var record = Concat(
            Ints(3), Ints(4), Bytes(5), Bytes(0xFF), Bytes(6), Bytes(0xFF),
            Ints(0x100001), Ints(0), Bytes(2), Bytes(0xFF), Bytes(0xFF), Bytes(0xFF), Bytes(0x00),
            Ints(0), Bytes(0x00), new byte[16], Ints(1), Ints(0x02000001));
        var data = BuildMetadata(105,
            (InterfaceOffsetsTable, Concat(Bytes(0x00), Ints(0)), 1),
            (TypeDefinitionsTable, record, 1));

        var result = MetadataParser.Parse(data);

        Assert.True(result.IsOk, result.Error);
        var type = Assert.Single(result.Value!.Types);
        Assert.Equal(0, type.FieldStart);
        Assert.Equal(2, type.MethodStart);
        Assert.Equal(0x02000001u, type.Token);
    }

    [Fact]
    public void Version106GenericContainerIsCountUShortFlagByteAndIndex()
    {
        var record = Concat(
            Ints(3), Ints(4), Bytes(5), Bytes(0xFF), Bytes(6), Bytes(0),
            Ints(0x100001), Bytes(0xFF), Bytes(0xFF), Bytes(0xFF), Bytes(0xFF), Bytes(0xFF), Bytes(0x00),
            Ints(0), Bytes(0x00), new byte[16], Ints(1), Ints(0x02000001));
        var container = Concat(Ints(0), Bytes(3, 0), Bytes(1), Bytes(5));
        var data = BuildMetadata(106,
            (InterfaceOffsetsTable, Concat(Bytes(0x00), Ints(0)), 1),
            (GenericContainersTable, container, 1),
            (TypeDefinitionsTable, record, 1));

        var result = MetadataParser.Parse(data);

        Assert.True(result.IsOk, result.Error);
        var type = Assert.Single(result.Value!.Types);
        Assert.Equal(0, type.GenericContainerIndex);
        Assert.Equal(-1, type.FieldStart);
        var generic = Assert.Single(result.Value!.GenericContainers);
        Assert.Equal(0, generic.OwnerIndex);
        Assert.Equal(3, generic.TypeArgc);
        Assert.Equal(1, generic.IsMethod);
        Assert.Equal(5, generic.GenericParameterStart);
    }

    [Fact]
    public void Version108ParsesButHeaderHasNineMoreSections()
    {
        var data = BuildMetadata(108,
            (InterfaceOffsetsTable, Concat(Bytes(0x00), Ints(0)), 1),
            (TypeDefinitionsTable, new byte[0], 0));

        var result = MetadataParser.Parse(data);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(108, result.Value!.Version);
    }

    [Fact]
    public void NestedTypeEntriesUseTheWidthStoredInTheTable()
    {
        var data = BuildMetadata(104,
            (InterfaceOffsetsTable, Concat(Bytes(0x00), Ints(0)), 1),
            (NestedTypesTable, Ints(7, 300), 2));

        var result = MetadataParser.Parse(data);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(new[] { 7, 300 }, result.Value!.NestedTypes);
    }

    [Fact]
    public void EnumWhoseParentIsItsUnderlyingTypeGetsSystemEnumAsParent()
    {
        byte[] Type(int name, byte byval, byte parent, int bitfield) => Concat(
            Ints(name), Ints(5), Bytes(byval), Bytes(0xFF), Bytes(parent), Bytes(0xFF),
            Ints(0), Ints(-1), Ints(-1), Bytes(0xFF), Bytes(0xFF), Bytes(0xFF), Bytes(0xFF),
            Ints(0), Bytes(0xFF), new byte[16], Ints(bitfield), Ints(0x02000001));
        var strings = System.Text.Encoding.ASCII.GetBytes("Enum\0System\0Color\0Mode\0");
        var data = BuildMetadata(104,
            (StringTable, strings, strings.Length),
            (InterfaceOffsetsTable, Concat(Bytes(0x00), Ints(0)), 1),
            (TypeDefinitionsTable, Concat(Type(0, 10, 0xFF, 0), Type(12, 11, 8, 3), Type(18, 12, 10, 3)), 3));

        var result = MetadataParser.Parse(data);

        Assert.True(result.IsOk, result.Error);
        var types = result.Value!.Types;
        Assert.Equal((10, 8), (types[1].ParentIndex, types[1].ElementTypeIndex));
        Assert.Equal((10, -1), (types[2].ParentIndex, types[2].ElementTypeIndex));
        Assert.Equal(-1, types[0].ParentIndex);
    }

    private static byte[] BuildMetadata(int version, params (int LegacyIndex, byte[] Bytes, int Count)[] tables)
    {
        int slotCount = 31 + (version >= 104 ? 1 : 0) + (version >= 108 ? 9 : 0);
        int headerSize = 8 + slotCount * 12;
        var headers = new (int Offset, int Size, int Count)[slotCount];
        var body = new MemoryStream();
        foreach (var (legacyIndex, bytes, count) in tables)
        {
            int slot = version >= 104 && legacyIndex > 19 ? legacyIndex + 1 : legacyIndex;
            headers[slot] = (headerSize + (int)body.Length, bytes.Length, count);
            body.Write(bytes);
        }

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(MetadataParser.Sanity);
            writer.Write(version);
            foreach (var (offset, size, count) in headers)
            {
                writer.Write(offset);
                writer.Write(size);
                writer.Write(count);
            }
            writer.Write(body.ToArray());
        }
        return stream.ToArray();
    }

    private static byte[] Ints(params int[] values) =>
        values.SelectMany(BitConverter.GetBytes).ToArray();

    private static byte[] Bytes(params byte[] values) => values;

    private static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();
}
