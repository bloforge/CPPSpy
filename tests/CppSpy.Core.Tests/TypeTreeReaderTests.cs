using System.Buffers.Binary;
using System.Text;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TypeTreeReaderTests
{
    private const uint CommonFlag = 0x80000000;

    [Fact]
    public void ReadsNodesWithBufferAndCommonStrings()
    {
        byte[] buffer = Encoding.ASCII.GetBytes("Base\0m_X\0");
        byte[] data = Blob(buffer,
            Node(1, 0, 0, CommonFlag | 0, CommonFlag | 427, -1, 0, 0),
            Node(1, 1, 0, CommonFlag | 222, 5, 4, 1, 0x4000));

        var cursor = new ByteCursor(data, 0, data.Length, false);
        var tree = TypeTreeReader.Read(cursor, 17);

        Assert.Equal(data.Length, cursor.Position);
        Assert.Equal(2, tree.Nodes.Count);
        Assert.Equal(new TypeTreeNode(1, 0, 0, "AABB", "m_Name", -1, 0, 0), tree.Nodes[0]);
        Assert.Equal(new TypeTreeNode(1, 1, 0, "int", "m_X", 4, 1, 0x4000), tree.Nodes[1]);
    }

    [Fact]
    public void ReadsBufferOffsetsAsNullTerminatedStrings()
    {
        byte[] buffer = Encoding.ASCII.GetBytes("Vector3f\0x\0");
        byte[] data = Blob(buffer, Node(1, 0, 0, 0, 9, 12, 0, 0));

        var tree = TypeTreeReader.Read(new ByteCursor(data, 0, data.Length, false), 18);

        Assert.Equal("Vector3f", tree.Nodes[0].Type);
        Assert.Equal("x", tree.Nodes[0].Name);
    }

    [Fact]
    public void ConsumesTheExtraHashForVersion19AndLater()
    {
        byte[] buffer = Encoding.ASCII.GetBytes("int\0");
        byte[] data = Blob(buffer, Node(1, 0, 0, CommonFlag | 222, CommonFlag | 427, 4, 0, 0, hash: 0x1122334455667788));
        var cursor = new ByteCursor(data, 0, data.Length, false);

        var tree = TypeTreeReader.Read(cursor, 19);

        Assert.Equal(data.Length, cursor.Position);
        Assert.Equal("int", tree.Nodes[0].Type);
        Assert.Equal("m_Name", tree.Nodes[0].Name);
    }

    [Fact]
    public void CommonStringTableUsesTheReferenceOffsets()
    {
        Assert.True(CommonTypeStrings.TryGet(0, out var first));
        Assert.Equal("AABB", first);
        Assert.True(CommonTypeStrings.TryGet(5, out var second));
        Assert.Equal("AnimationClip", second);
        Assert.True(CommonTypeStrings.TryGet(427, out var name));
        Assert.Equal("m_Name", name);
        Assert.True(CommonTypeStrings.TryGet(884, out var transform));
        Assert.Equal("Transform", transform);
        Assert.True(CommonTypeStrings.TryGet(1161, out var hash));
        Assert.Equal("Hash128", hash);
        Assert.False(CommonTypeStrings.TryGet(2, out _));
    }

    [Fact]
    public void RejectsANegativeNodeCount()
    {
        byte[] data = Blob([]);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0, 4), -1);

        Assert.Throws<AssetFormatException>(() => TypeTreeReader.Read(new ByteCursor(data, 0, data.Length, false), 17));
    }

    [Fact]
    public void RejectsANodeCountPastTheEnd()
    {
        byte[] data = Blob([], Node(1, 0, 0, 0, 0, 0, 0, 0));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(0, 4), 1000);

        Assert.Throws<AssetFormatException>(() => TypeTreeReader.Read(new ByteCursor(data, 0, data.Length, false), 17));
    }

    [Fact]
    public void RejectsABufferPastTheEnd()
    {
        byte[] data = Blob([], Node(1, 0, 0, 0, 0, 0, 0, 0));
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(4, 4), 50);

        Assert.Throws<AssetFormatException>(() => TypeTreeReader.Read(new ByteCursor(data, 0, data.Length, false), 17));
    }

    private static byte[] Blob(byte[] buffer, params byte[][] nodes)
    {
        var stream = new MemoryStream();
        var header = new byte[8];
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(0, 4), nodes.Length);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4, 4), buffer.Length);
        stream.Write(header);
        foreach (var node in nodes) stream.Write(node);
        stream.Write(buffer);
        return stream.ToArray();
    }

    private static byte[] Node(ushort version, byte level, byte flags, uint typeOffset, uint nameOffset, int byteSize, int index, int meta, ulong hash = 0)
    {
        bool withHash = hash != 0;
        var bytes = new byte[withHash ? 32 : 24];
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(0, 2), version);
        bytes[2] = level;
        bytes[3] = flags;
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4, 4), typeOffset);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(8, 4), nameOffset);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12, 4), byteSize);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16, 4), index);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(20, 4), meta);
        if (withHash) BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(24, 8), hash);
        return bytes;
    }
}
