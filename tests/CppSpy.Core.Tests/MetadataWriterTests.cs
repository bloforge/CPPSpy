using System.Buffers.Binary;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Metadata;

namespace CppSpy.Core.Tests;

public class MetadataWriterTests
{
    [Theory]
    [InlineData(29)]
    [InlineData(31)]
    [InlineData(35)]
    [InlineData(37)]
    [InlineData(38)]
    [InlineData(39)]
    [InlineData(104)]
    [InlineData(108)]
    public void NewTypeReadsBackThroughMetadataParser(int version)
    {
        var writer = Open(EmptyMetadata(version));
        int image = writer.AddImage("Assembly-CSharp.dll").Value;
        var spec = new ScriptTypeSpec("Player", "Game", 42, -1, 0x00100001,
            [new ScriptFieldSpec("speed", 5), new ScriptFieldSpec("target", 7)],
            [new ScriptMethodSpec("Update", 1, 0x86, [new ScriptParameterSpec("dt", 6)])]);

        var written = writer.AddType(image, spec).Value!;
        var parsed = Parse(writer.Build());

        Assert.Equal(0, written.TypeIndex);
        var type = Assert.Single(parsed.Types);
        Assert.Equal("Player", parsed.GetString(type.NameIndex));
        Assert.Equal("Game", parsed.GetString(type.NamespaceIndex));
        Assert.Equal(42, type.ByvalTypeIndex);
        Assert.Equal(-1, type.ParentIndex);
        Assert.Equal(-1, type.ElementTypeIndex);
        Assert.Equal(-1, type.GenericContainerIndex);
        Assert.Equal(0x00100001u, type.Flags);
        Assert.Equal(0x02000001u, type.Token);
        Assert.Equal((0, 2, 1), (type.FieldStart, (int)type.FieldCount, (int)type.MethodCount));
        Assert.Equal(new[] { "speed", "target" }, parsed.Fields.Select(f => parsed.GetString(f.NameIndex)));
        Assert.Equal(new[] { 5, 7 }, parsed.Fields.Select(f => f.TypeIndex));
        Assert.Equal(new uint[] { 0x04000001, 0x04000002 }, parsed.Fields.Select(f => f.Token));
    }

    [Theory]
    [InlineData(29)]
    [InlineData(31)]
    public void NewMethodAndParameterReadBack(int version)
    {
        var writer = Open(EmptyMetadata(version));
        int image = writer.AddImage("Assembly-CSharp.dll").Value;
        writer.AddType(image, new ScriptTypeSpec("Player", "", 42, -1, 0,
            [],
            [new ScriptMethodSpec("Update", 1, 0x86, [new ScriptParameterSpec("dt", 6)])]));

        var parsed = Parse(writer.Build());

        var method = Assert.Single(parsed.Methods);
        Assert.Equal("Update", parsed.GetString(method.NameIndex));
        Assert.Equal(0, method.DeclaringType);
        Assert.Equal(1, method.ReturnType);
        Assert.Equal(0, method.ParameterStart);
        Assert.Equal(1, method.ParameterCount);
        Assert.Equal(0x06000001u, method.Token);
        Assert.Equal((ushort)0x86, method.Flags);
        Assert.Equal(ushort.MaxValue, method.Slot);
        var parameter = Assert.Single(parsed.Parameters);
        Assert.Equal("dt", parsed.GetString(parameter.NameIndex));
        Assert.Equal(6, parameter.TypeIndex);
        Assert.Equal(0x08000001u, parameter.Token);
    }

    [Fact]
    public void ImageAndAssemblyRowsDescribeTheNewImage()
    {
        var writer = Open(EmptyMetadata(31));
        int image = writer.AddImage("CppSpy.Scripts.dll").Value;
        writer.AddType(image, new ScriptTypeSpec("Probe", "", 9, -1, 0, [], []));

        var parsed = Parse(writer.Build());

        var imageDef = Assert.Single(parsed.Images);
        Assert.Equal("CppSpy.Scripts.dll", parsed.GetString(imageDef.NameIndex));
        Assert.Equal((0, 1u), (imageDef.TypeStart, imageDef.TypeCount));
        Assert.Equal(0x23000001u, imageDef.Token);
        Assert.Equal(-1, imageDef.EntryPointIndex);
        var assembly = Assert.Single(parsed.Assemblies);
        Assert.Equal(0, assembly.ImageIndex);
        Assert.Equal(0x20000001u, assembly.Token);
        Assert.Equal("CppSpy.Scripts", parsed.GetString(assembly.NameIndex));
    }

    [Fact]
    public void SecondImageAppendsAfterExistingTypesWithoutMovingThem()
    {
        var writer = Open(EmptyMetadata(31));
        int first = writer.AddImage("Assembly-CSharp.dll").Value;
        writer.AddType(first, new ScriptTypeSpec("Old", "", 1, -1, 0, [], [new ScriptMethodSpec("Awake", 2, 0x86, [])]));
        int second = writer.AddImage("CppSpy.Scripts.dll").Value;
        var added = writer.AddType(second, new ScriptTypeSpec("New", "Mod", 3, 0, 0x00100001,
            [new ScriptFieldSpec("count", 4)],
            [new ScriptMethodSpec("Update", 2, 0x86, [new ScriptParameterSpec("dt", 5)])])).Value!;

        var parsed = Parse(writer.Build());

        Assert.Equal((0, 1), (first, second));
        Assert.Equal(1, added.TypeIndex);
        Assert.Equal(new[] { "Old", "New" }, parsed.Types.Select(t => parsed.GetString(t.NameIndex)));
        Assert.Equal((0, 1), (parsed.Images[0].TypeStart, (int)parsed.Images[0].TypeCount));
        Assert.Equal((1, 1), (parsed.Images[1].TypeStart, (int)parsed.Images[1].TypeCount));
        Assert.Equal(new[] { "Awake", "Update" }, parsed.Methods.Select(m => parsed.GetString(m.NameIndex)));
        Assert.Equal(0x06000002u, parsed.Methods[1].Token);
        Assert.Equal(1, parsed.Methods[1].DeclaringType);
        Assert.Equal(1, parsed.Types[1].MethodStart);
        Assert.Equal(1, parsed.Types[1].MethodCount);
        Assert.Equal(0, parsed.Types[1].ParentIndex);
        Assert.Equal(0, parsed.Methods[1].ParameterStart);
        Assert.Equal(1, parsed.Methods[1].ParameterCount);
        Assert.Equal(0, parsed.Types[1].FieldStart);
        Assert.Equal("Mod", parsed.TypeNamespace(1));
    }

    [Fact]
    public void TypesCannotBeAddedToAnImageThatIsNotTheNewest()
    {
        var writer = Open(EmptyMetadata(31));
        int first = writer.AddImage("Assembly-CSharp.dll").Value;
        writer.AddType(first, new ScriptTypeSpec("Early", "", 1, -1, 0, [], []));
        writer.AddImage("Other.dll");

        var result = writer.AddType(first, new ScriptTypeSpec("Late", "", 2, -1, 0, [], []));

        Assert.False(result.IsOk);
        Assert.Contains("newest image", result.Error);
    }

    [Fact]
    public void DuplicateImageNameIsRefused()
    {
        var writer = Open(EmptyMetadata(31));
        writer.AddImage("Assembly-CSharp.dll");

        var result = writer.AddImage("Assembly-CSharp.dll");

        Assert.False(result.IsOk);
    }

    [Fact]
    public void ParentOutsideTheTypeTableIsRefused()
    {
        var writer = Open(EmptyMetadata(31));
        int image = writer.AddImage("Assembly-CSharp.dll").Value;

        var result = writer.AddType(image, new ScriptTypeSpec("Child", "", 1, 5, 0, [], []));

        Assert.False(result.IsOk);
    }

    [Fact]
    public void EmptyMemberNameIsRefusedAndWritesNothing()
    {
        var writer = Open(EmptyMetadata(31));
        int image = writer.AddImage("Assembly-CSharp.dll").Value;

        var result = writer.AddType(image, new ScriptTypeSpec("Bad", "", 1, -1, 0, [new ScriptFieldSpec("", 2)], []));

        Assert.False(result.IsOk);
        Assert.Equal(0, writer.TypeCount);
        Assert.Equal(0, writer.FieldCount);
    }

    [Theory]
    [InlineData(24)]
    [InlineData(40)]
    [InlineData(109)]
    public void UnsupportedVersionIsRefused(int version)
    {
        var result = MetadataWriter.Open(EmptyMetadata(version));

        Assert.False(result.IsOk);
        Assert.Contains("not supported", result.Error);
    }

    [Fact]
    public void EncryptedMetadataIsRefused()
    {
        var data = EmptyMetadata(31);
        BinaryPrimitives.WriteUInt32LittleEndian(data, 0x12345678);

        Assert.False(MetadataWriter.Open(data).IsOk);
    }

    [Fact]
    public void AddingPastAnIndexWidthBoundaryIsRefused()
    {
        var writer = Open(EmptyMetadata(38));
        int image = writer.AddImage("Assembly-CSharp.dll").Value;
        for (int i = 0; i < 255; i++)
            Assert.True(writer.AddType(image, new ScriptTypeSpec($"T{i}", "", 1, -1, 0, [], [])).IsOk);

        var result = writer.AddType(image, new ScriptTypeSpec("T255", "", 1, -1, 0, [], []));

        Assert.False(result.IsOk);
        Assert.Contains("widen an index", result.Error);
        Assert.Equal(255, writer.TypeCount);
    }

    [Fact]
    public void BuildWithoutChangesIsStableAndParses()
    {
        var writer = Open(EmptyMetadata(31));
        int image = writer.AddImage("Assembly-CSharp.dll").Value;
        writer.AddType(image, new ScriptTypeSpec("Stable", "", 1, -1, 0, [new ScriptFieldSpec("x", 2)], []));
        var first = writer.Build();

        var reopened = Open(first);

        Assert.Equal(first, reopened.Build());
        Assert.Single(Parse(first).Types);
    }

    private static MetadataWriter Open(byte[] data)
    {
        var result = MetadataWriter.Open(data);
        Assert.True(result.IsOk, result.Error);
        return result.Value!;
    }

    private static Il2CppMetadata Parse(byte[] data)
    {
        var result = MetadataParser.Parse(data);
        Assert.True(result.IsOk, result.Error);
        return result.Value!;
    }

    private static byte[] EmptyMetadata(int version)
    {
        int slots = 31 + (version >= 104 ? 1 : 0) + (version >= 108 ? 9 : 0);
        int entry = version >= 38 ? 12 : 8;
        int headerSize = 8 + slots * entry;
        var data = new byte[headerSize];
        BinaryPrimitives.WriteUInt32LittleEndian(data, MetadataParser.Sanity);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4), version);
        for (int slot = 0; slot < slots; slot++) BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8 + slot * entry), headerSize);
        return data;
    }
}
