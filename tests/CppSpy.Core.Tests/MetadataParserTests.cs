using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class MetadataParserTests
{
    private const int TypeDefinitionsTable = 19;
    private const int TableCount = 31;

    [Theory]
    [InlineData(35)]
    [InlineData(36)]
    [InlineData(37)]
    public void ReadsTypeDefinitionsWithoutElementTypeIndexFrom35(int version)
    {
        var data = BuildMetadata(version, TypeRecord(withElementType: false));

        var result = MetadataParser.Parse(data);

        Assert.True(result.IsOk, result.Error);
        var type = Assert.Single(result.Value!.Types);
        Assert.Equal(7, type.NameIndex);
        Assert.Equal(8, type.NamespaceIndex);
        Assert.Equal(9, type.ByvalTypeIndex);
        Assert.Equal(-1, type.DeclaringTypeIndex);
        Assert.Equal(10, type.ParentIndex);
        Assert.Equal(-1, type.ElementTypeIndex);
        Assert.Equal(-1, type.GenericContainerIndex);
        Assert.Equal(0x00100001u, type.Flags);
        Assert.True(type.IsValueType);
        Assert.Equal(0x02000005u, type.Token);
    }

    [Fact]
    public void ReadsElementTypeIndexBefore35()
    {
        var data = BuildMetadata(34, TypeRecord(withElementType: true));

        var result = MetadataParser.Parse(data);

        Assert.True(result.IsOk, result.Error);
        var type = Assert.Single(result.Value!.Types);
        Assert.Equal(11, type.ElementTypeIndex);
        Assert.Equal(10, type.ParentIndex);
        Assert.Equal(0x02000005u, type.Token);
    }

    [Fact]
    public void RejectsTypeRecordWithElementTypeFrom35()
    {
        var data = BuildMetadata(35, TypeRecord(withElementType: true));

        var result = MetadataParser.Parse(data);

        Assert.False(result.IsOk);
    }

    private static byte[] BuildMetadata(int version, byte[] typeRecord)
    {
        int headerSize = 8 + TableCount * 8;
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(MetadataParser.Sanity);
            writer.Write(version);
            for (int table = 0; table < TableCount; table++)
            {
                bool typeTable = table == TypeDefinitionsTable;
                writer.Write(table == 0 || typeTable ? headerSize : 0);
                writer.Write(typeTable ? typeRecord.Length : 0);
            }
            writer.Write(typeRecord);
        }
        return stream.ToArray();
    }

    private static byte[] TypeRecord(bool withElementType)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream))
        {
            writer.Write(7);
            writer.Write(8);
            writer.Write(9);
            writer.Write(-1);
            writer.Write(10);
            if (withElementType) writer.Write(11);
            writer.Write(-1);
            writer.Write(0x00100001u);
            for (int i = 0; i < 8; i++) writer.Write(0);
            for (int i = 0; i < 8; i++) writer.Write((ushort)0);
            writer.Write(1u);
            writer.Write(0x02000005u);
        }
        return stream.ToArray();
    }
}
