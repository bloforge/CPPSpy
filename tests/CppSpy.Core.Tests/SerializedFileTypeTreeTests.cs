using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class SerializedFileTypeTreeTests
{
    private const uint CommonFlag = 0x80000000;
    private static readonly byte[] ObjectBytes = [0x2A, 0x00, 0x00, 0x00];

    [Fact]
    public void WritesTheFieldsOfAnObjectAsJson()
    {
        var file = Open(BuildFile(17, treeEnabled: true, StructBlob(17)));

        var json = TreeObjectReader.Json(file, Assert.Single(file.Objects));

        Assert.True(json.IsOk, json.Error);
        using var document = JsonDocument.Parse(json.Value!);
        Assert.Equal("Texture2D", document.RootElement.GetProperty("type").GetString());
        Assert.Equal(42, document.RootElement.GetProperty("fields").GetProperty("m_Value").GetInt32());
    }

    [Fact]
    public void RefusesAnObjectWhoseFileHasNoTree()
    {
        var file = Open(BuildFile(17, treeEnabled: false, []));

        var json = TreeObjectReader.Json(file, Assert.Single(file.Objects));

        Assert.False(json.IsOk);
        Assert.Equal("this object has no type tree in its file", json.Error);
    }

    [Fact]
    public void KeepsEachTypesTreeAndTheTypeIndexOfAnObject()
    {
        var file = Open(BuildFile(17, treeEnabled: true, NodeBlob(version: 17)));

        var obj = Assert.Single(file.Objects);
        Assert.Equal(28, obj.ClassId);
        Assert.Equal(0, obj.TypeIndex);
        var tree = file.TypeTreeOf(obj);
        Assert.NotNull(tree);
        var node = Assert.Single(tree.Nodes);
        Assert.Equal("int", node.Type);
        Assert.Equal("m_Value", node.Name);
        Assert.Equal(4, node.ByteSize);
        Assert.Equal(ObjectBytes, file.ObjectBytes(obj).Value);
    }

    [Fact]
    public void OpensVersion18FilesWithTwentyFourByteNodes()
    {
        var file = Open(BuildFile(18, treeEnabled: true, NodeBlob(version: 18)));

        var obj = Assert.Single(file.Objects);
        Assert.Equal("m_Value", Assert.Single(file.TypeTreeOf(obj)!.Nodes).Name);
        Assert.Equal(ObjectBytes, file.ObjectBytes(obj).Value);
    }

    [Fact]
    public void ReturnsNoTreeWhenTheFileHasNone()
    {
        var file = Open(BuildFile(17, treeEnabled: false, []));

        var obj = Assert.Single(file.Objects);
        Assert.Null(file.TypeTreeOf(obj));
        Assert.Equal(ObjectBytes, file.ObjectBytes(obj).Value);
    }

    [Fact]
    public void PreviewsAnObjectWithATreeAsJson()
    {
        var file = Open(BuildFile(17, treeEnabled: true, StructBlob(17)));
        var row = new AssetRow("test.assets", file, Assert.Single(file.Objects), "Material", "");

        var text = AssetPreview.Describe(row);

        Assert.Contains("\"m_Value\": 42", text);
    }

    [Fact]
    public void ExportsAnObjectAsAJsonFileInTheChosenFolder()
    {
        var file = Open(BuildFile(17, treeEnabled: true, StructBlob(17)));
        var row = new AssetRow("test.assets", file, Assert.Single(file.Objects), "Material", "");
        string folder = Path.Combine(Path.GetTempPath(), "cppspy-json-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var result = AssetExporter.ExportJson([row], folder);

            Assert.True(result.IsOk, result.Error);
            Assert.Equal(1, result.Value);
            Assert.Contains("\"m_Value\": 42", File.ReadAllText(Path.Combine(folder, "Material_7.json")));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    private static SerializedFile Open(byte[] data)
    {
        var opened = SerializedFile.Open(data);
        Assert.True(opened.IsOk, opened.Error);
        return opened.Value!;
    }

    private static byte[] StructBlob(uint version)
    {
        var buffer = Encoding.ASCII.GetBytes("m_Value\0");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(2);
        writer.Write(buffer.Length);
        WriteNode(writer, version, 0, CommonFlag | 874, CommonFlag | 427, 4);
        WriteNode(writer, version, 1, CommonFlag | 222, 0, 4);
        writer.Write(buffer);
        writer.Flush();
        return stream.ToArray();
    }

    private static void WriteNode(BinaryWriter writer, uint version, byte level, uint typeOffset, uint nameOffset, int byteSize)
    {
        writer.Write((ushort)1);
        writer.Write(level);
        writer.Write((byte)0);
        writer.Write(typeOffset);
        writer.Write(nameOffset);
        writer.Write(byteSize);
        writer.Write(0);
        writer.Write(0);
        if (version >= 19) writer.Write(0L);
    }

    private static byte[] NodeBlob(uint version)
    {
        var buffer = Encoding.ASCII.GetBytes("m_Value\0");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(1);
        writer.Write(buffer.Length);
        writer.Write((ushort)1);
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write(0x80000000u | 222);
        writer.Write(0u);
        writer.Write(4);
        writer.Write(0);
        writer.Write(0);
        if (version >= 19) writer.Write(0L);
        writer.Write(buffer);
        writer.Flush();
        return stream.ToArray();
    }

    private static byte[] BuildFile(uint version, bool treeEnabled, byte[] treeBlob)
    {
        using var metadata = new MemoryStream();
        using (var writer = new BinaryWriter(metadata, Encoding.ASCII, leaveOpen: true))
        {
            writer.Write(Encoding.ASCII.GetBytes("2019.4.0f1\0"));
            writer.Write(0x0Du);
            writer.Write(treeEnabled);
            writer.Write(1);
            writer.Write(28);
            writer.Write(false);
            writer.Write((ushort)0);
            writer.Write(new byte[16]);
            if (treeEnabled)
            {
                writer.Write(treeBlob);
            }
            writer.Write(1);
            Pad(writer);
            writer.Write(7L);
            writer.Write(0u);
            writer.Write((uint)ObjectBytes.Length);
            writer.Write(0);
            writer.Write(0);
            writer.Write(0);
            writer.Write(Encoding.ASCII.GetBytes("\0"));
            writer.Flush();
        }

        byte[] meta = metadata.ToArray();
        int dataOffset = 20 + meta.Length;
        byte[] file = new byte[dataOffset + ObjectBytes.Length];
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(0, 4), (uint)meta.Length);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(4, 4), (uint)file.Length);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(8, 4), version);
        BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(12, 4), (uint)dataOffset);
        meta.CopyTo(file, 20);
        ObjectBytes.CopyTo(file, dataOffset);
        return file;
    }

    private static void Pad(BinaryWriter writer)
    {
        while (writer.BaseStream.Position % 4 != 0) writer.Write((byte)0);
    }
}
