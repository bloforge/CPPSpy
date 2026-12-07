using System.Text;

namespace CppSpy.Core.Assets;

internal static class TypeTreeReader
{
    private const uint CommonStringFlag = 0x80000000;
    private const int NodeSize = 24;
    private const int NodeSizeWithTypeFlags = 32;
    private const int TypeTreeNodeWithTypeFlags = 19;

    public static TypeTree Read(ByteCursor cursor, uint version)
    {
        int nodeCount = cursor.ReadInt32();
        int bufferSize = cursor.ReadInt32();
        if (nodeCount < 0 || bufferSize < 0) throw new AssetFormatException("type tree size is out of range");
        int nodeSize = version >= TypeTreeNodeWithTypeFlags ? NodeSizeWithTypeFlags : NodeSize;
        if ((long)nodeCount * nodeSize > cursor.Remaining) throw new AssetFormatException("type tree node count is out of range");

        var raw = new List<(int Version, int Level, int Flags, uint TypeOffset, uint NameOffset, int ByteSize, int Index, int MetaFlag)>(nodeCount);
        for (int i = 0; i < nodeCount; i++)
        {
            int nodeVersion = cursor.ReadUInt16();
            int level = cursor.ReadByte();
            int flags = cursor.ReadByte();
            uint typeOffset = cursor.ReadUInt32();
            uint nameOffset = cursor.ReadUInt32();
            int byteSize = cursor.ReadInt32();
            int index = cursor.ReadInt32();
            int metaFlag = cursor.ReadInt32();
            if (nodeSize == NodeSizeWithTypeFlags) cursor.ReadUInt64();
            raw.Add((nodeVersion, level, flags, typeOffset, nameOffset, byteSize, index, metaFlag));
        }

        if (bufferSize > cursor.Remaining) throw new AssetFormatException("type tree string buffer is out of range");
        byte[] buffer = cursor.ReadBytes(bufferSize);
        var nodes = raw.Select(node => new TypeTreeNode(
            node.Version, node.Level, node.Flags, ResolveString(buffer, node.TypeOffset), ResolveString(buffer, node.NameOffset),
            node.ByteSize, node.Index, node.MetaFlag)).ToList();
        return new TypeTree(nodes);
    }

    private static string ResolveString(byte[] buffer, uint value)
    {
        if ((value & CommonStringFlag) != 0)
        {
            uint index = value & ~CommonStringFlag;
            return CommonTypeStrings.TryGet(index, out var common) ? common : index.ToString();
        }
        if (value >= (uint)buffer.Length) return string.Empty;
        int start = (int)value;
        int end = Array.IndexOf(buffer, (byte)0, start);
        if (end < 0) end = buffer.Length;
        return Encoding.UTF8.GetString(buffer, start, end - start);
    }
}
