using System.Text;

namespace CppSpy.Core.Assets;

internal sealed class TreeValueReader
{
    private const int AlignFlag = 0x4000;
    private const int MaxDepth = 64;
    private const int MaxListedBytes = 256;
    private const string ShaderForm = "m_ParsedForm";

    private readonly IReadOnlyList<TypeTreeNode> _nodes;
    private readonly ByteCursor _cursor;
    private readonly List<string> _notes = [];
    private readonly Dictionary<int, List<int>> _children = [];
    private bool _stopped;
    private bool _nameOnly;
    private AssetValue? _name;

    private TreeValueReader(IReadOnlyList<TypeTreeNode> nodes, ByteCursor cursor)
    {
        _nodes = nodes;
        _cursor = cursor;
    }

    public static string? ReadName(TypeTree tree, ByteCursor cursor)
    {
        if (tree.Nodes.Count == 0) return null;
        var reader = new TreeValueReader(tree.Nodes, cursor) { _nameOnly = true };
        reader.ReadNode(0, 1);
        return reader._name?.Value as string;
    }

    public static Result<AssetValue> Read(TypeTree tree, byte[] data, bool bigEndian)
    {
        if (tree.Nodes.Count == 0) return Result<AssetValue>.Fail("type tree is empty");
        var reader = new TreeValueReader(tree.Nodes, new ByteCursor(data, 0, data.Length, bigEndian));
        var root = reader.ReadNode(0, 1);
        if (root is null) root = new AssetValue(tree.Nodes[0].Name, AssetKind.Struct, tree.Nodes[0].Type, null, []);
        if (reader.SubtreeEnd(0) != tree.Nodes.Count) reader._notes.Add("the type tree has nodes outside its root; they were not read");
        if (!reader._stopped && reader._cursor.Remaining > 0) reader._notes.Add($"{reader._cursor.Remaining:N0} bytes left after the last field; the type tree may not match");
        return Result<AssetValue>.Ok(root with { Notes = reader._notes.ToList() });
    }

    private AssetValue? ReadNode(int index, int depth)
    {
        if (_stopped) return null;
        if (depth > MaxDepth) return Stop($"depth limit {MaxDepth} reached at {_nodes[index].Name}");
        var node = _nodes[index];
        if (node.Type is "ReferencedObject" or "ManagedReferencesRegistry") return Stop($"{node.Type} is not decoded");
        try
        {
            var children = DirectChildren(index);
            if (PrimitiveKind(node.Type) is { } kind) return ReadPrimitive(node, kind);
            if (node.Type == "string") return ReadString(index, children);
            if (node.Type == "TypelessData") return ReadTypeless(index, children);
            if (node.Type == "map") return ReadMap(index, children, depth);
            if (children.Count > 0 && _nodes[children[0]].Type == "Array") return ReadVector(index, children[0], depth);
            return ReadStruct(index, children, depth);
        }
        catch (AssetFormatException exception)
        {
            return Stop(exception.Message);
        }
    }

    private AssetValue? ReadPrimitive(TypeTreeNode node, AssetKind kind)
    {
        object value = kind switch
        {
            AssetKind.Bool => _cursor.ReadByte() != 0,
            AssetKind.I8 => (sbyte)_cursor.ReadByte(),
            AssetKind.U8 => _cursor.ReadByte(),
            AssetKind.I16 => (short)_cursor.ReadUInt16(),
            AssetKind.U16 => _cursor.ReadUInt16(),
            AssetKind.I32 => _cursor.ReadInt32(),
            AssetKind.U32 => _cursor.ReadUInt32(),
            AssetKind.I64 => _cursor.ReadInt64(),
            AssetKind.U64 => _cursor.ReadUInt64(),
            AssetKind.F32 => BitConverter.Int32BitsToSingle(_cursor.ReadInt32()),
            _ => BitConverter.Int64BitsToDouble(_cursor.ReadInt64()),
        };
        Align(HasFlag(node));
        return new AssetValue(node.Name, kind, node.Type, value, null);
    }

    private AssetValue ReadString(int index, List<int> children)
    {
        var node = _nodes[index];
        int length = _cursor.ReadInt32();
        if (length < 0 || length > _cursor.Remaining) throw new AssetFormatException($"string length {length} is larger than the bytes left at {node.Name}");
        string text = Encoding.UTF8.GetString(_cursor.ReadBytes(length));
        bool align = HasFlag(node) || children.Any(child => HasFlag(_nodes[child]));
        Align(align);
        return new AssetValue(node.Name, AssetKind.String, node.Type, text, null);
    }

    private AssetValue ReadTypeless(int index, List<int> children)
    {
        var node = _nodes[index];
        int length = _cursor.ReadInt32();
        if (length < 0 || length > _cursor.Remaining) throw new AssetFormatException($"data length {length} is larger than the bytes left at {node.Name}");
        _cursor.Skip(length);
        bool align = HasFlag(node) || children.Any(child => HasFlag(_nodes[child]));
        Align(align);
        var size = new AssetValue("length", AssetKind.I32, "int", length, null);
        return new AssetValue(node.Name, AssetKind.Struct, node.Type, null, [size]);
    }

    private AssetValue ReadVector(int index, int arrayIndex, int depth)
    {
        var node = _nodes[index];
        var arrayNode = _nodes[arrayIndex];
        var arrayChildren = DirectChildren(arrayIndex);
        int dataIndex = arrayChildren.FirstOrDefault(child => _nodes[child].Name == "data", -1);
        if (dataIndex < 0) throw new AssetFormatException($"array {node.Name} has no data node");
        int count = _cursor.ReadInt32();
        if (count < 0 || count > _cursor.Remaining) throw new AssetFormatException($"array length {count} is larger than the bytes left at {node.Name}");
        if (count > MaxListedBytes && !HasFlag(_nodes[dataIndex]) && PrimitiveKind(_nodes[dataIndex].Type) is AssetKind.U8 or AssetKind.I8)
        {
            _cursor.Skip(count);
            Align(HasFlag(node) || HasFlag(arrayNode));
            return new AssetValue(node.Name, AssetKind.Struct, node.Type, null, [new AssetValue("length", AssetKind.I32, "int", count, null)]);
        }
        var elements = new List<AssetValue>(Math.Min(count, 1 << 16));
        for (int i = 0; i < count && !_stopped; i++)
        {
            var element = ReadNode(dataIndex, depth + 1);
            if (element is not null) elements.Add(element with { Name = $"[{i}]" });
        }
        bool align = HasFlag(node) || HasFlag(arrayNode);
        Align(align);
        return new AssetValue(node.Name, AssetKind.Array, node.Type, null, elements);
    }

    private AssetValue ReadMap(int index, List<int> children, int depth)
    {
        var node = _nodes[index];
        var arrayIndex = children.FirstOrDefault(child => _nodes[child].Type == "Array", -1);
        if (arrayIndex < 0) throw new AssetFormatException($"map {node.Name} has no array node");
        var pairIndex = DirectChildren(arrayIndex).FirstOrDefault(child => _nodes[child].Name == "data", -1);
        if (pairIndex < 0) throw new AssetFormatException($"map {node.Name} has no pair node");
        var pairChildren = DirectChildren(pairIndex);
        if (pairChildren.Count != 2) throw new AssetFormatException($"map {node.Name} pair does not have a key and a value");
        int count = _cursor.ReadInt32();
        if (count < 0 || count > _cursor.Remaining) throw new AssetFormatException($"map length {count} is larger than the bytes left at {node.Name}");
        var pairs = new List<AssetValue>(count);
        for (int i = 0; i < count && !_stopped; i++)
        {
            var key = ReadNode(pairChildren[0], depth + 2);
            var value = ReadNode(pairChildren[1], depth + 2);
            if (key is null || value is null) break;
            pairs.Add(new AssetValue($"[{i}]", AssetKind.Struct, _nodes[pairIndex].Type, null, [key, value]));
        }
        bool align = HasFlag(node) || HasFlag(_nodes[arrayIndex]);
        Align(align);
        return new AssetValue(node.Name, AssetKind.Array, node.Type, null, pairs);
    }

    private AssetValue ReadStruct(int index, List<int> children, int depth)
    {
        var node = _nodes[index];
        var values = new List<AssetValue>(children.Count);
        foreach (int child in children)
        {
            if (_stopped) break;
            var value = ReadNode(child, depth + 1);
            if (value is not null) values.Add(value);
            if (_nameOnly && value is { Name: "m_Name", Kind: AssetKind.String } && (node.Name == ShaderForm || (depth == 1 && children.All(other => _nodes[other].Name != ShaderForm))))
            {
                _name = value;
                _stopped = true;
            }
        }
        Align(HasFlag(node));
        if (node.Type.StartsWith("PPtr<", StringComparison.Ordinal))
        {
            var pptr = new Dictionary<string, object?>
            {
                ["fileId"] = values.FirstOrDefault(value => value.Name == "m_FileID")?.Value,
                ["pathId"] = values.FirstOrDefault(value => value.Name == "m_PathID")?.Value,
            };
            return new AssetValue(node.Name, AssetKind.PPtr, node.Type, pptr, null);
        }
        return new AssetValue(node.Name, AssetKind.Struct, node.Type, null, values);
    }

    private List<int> DirectChildren(int index)
    {
        if (_children.TryGetValue(index, out var known)) return known;
        var children = new List<int>();
        int end = SubtreeEnd(index);
        int level = _nodes[index].Level;
        for (int child = index + 1; child < end; child = SubtreeEnd(child))
        {
            if (_nodes[child].Level != level + 1) throw new AssetFormatException($"type tree level jumps at {_nodes[child].Name}");
            children.Add(child);
        }
        _children[index] = children;
        return children;
    }

    private int SubtreeEnd(int index)
    {
        int end = index + 1;
        while (end < _nodes.Count && _nodes[end].Level > _nodes[index].Level) end++;
        return end;
    }

    private void Align(bool flag)
    {
        if (!flag) return;
        int aligned = (_cursor.Position + 3) & ~3;
        _cursor.Position = Math.Min(aligned, _cursor.End);
    }

    private static bool HasFlag(TypeTreeNode node) => (node.MetaFlag & AlignFlag) != 0;

    private AssetValue? Stop(string reason)
    {
        _notes.Add($"offset {_cursor.Position}: {reason}; decoding stopped");
        _stopped = true;
        return null;
    }

    private static AssetKind? PrimitiveKind(string type) => type switch
    {
        "bool" => AssetKind.Bool,
        "SInt8" => AssetKind.I8,
        "UInt8" or "char" => AssetKind.U8,
        "SInt16" or "short" => AssetKind.I16,
        "UInt16" or "unsigned short" => AssetKind.U16,
        "SInt32" or "int" => AssetKind.I32,
        "UInt32" or "unsigned int" or "Type*" => AssetKind.U32,
        "SInt64" or "long long" => AssetKind.I64,
        "UInt64" or "unsigned long long" or "FileSize" => AssetKind.U64,
        "float" => AssetKind.F32,
        "double" => AssetKind.F64,
        _ => null,
    };
}
