using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Assets;

public enum AssetKind { Bool, I8, U8, I16, U16, I32, U32, I64, U64, F32, F64, String, Array, Struct, PPtr, Unknown }

public sealed record AssetField(string Name, AssetType Type);

public sealed record AssetType(AssetKind Kind, string Name, IReadOnlyList<AssetField> Fields, AssetType? Element = null)
{
    public static readonly IReadOnlyList<AssetField> NoFields = Array.Empty<AssetField>();

    public static AssetType Primitive(AssetKind kind, string name) => new(kind, name, NoFields);

    public static AssetType ArrayOf(AssetType element) => new(AssetKind.Array, element.Name + "[]", NoFields, element);

    public static AssetType Struct(string name, params AssetField[] fields) => new(AssetKind.Struct, name, fields);

    public static AssetType Floats(string name, params string[] names) =>
        Struct(name, names.Select(field => new AssetField(field, Primitive(AssetKind.F32, "float"))).ToArray());
}

public sealed record AssetValue(string Name, AssetKind Kind, string Type, object? Value, IReadOnlyList<AssetValue>? Children, IReadOnlyList<string>? Notes = null);

public sealed class AssetLayoutReader
{
    public const int MaxDepth = 8;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly bool _bigEndian;
    private readonly List<string> _notes = new();
    private int _pos;
    private bool _stopped;

    public AssetLayoutReader(ReadOnlyMemory<byte> data, bool bigEndian)
    {
        _data = data;
        _bigEndian = bigEndian;
    }

    public IReadOnlyList<string> Notes => _notes;

    public int Position => _pos;

    public AssetValue ReadObject(string name, AssetType type)
    {
        var children = new List<AssetValue>();
        foreach (var field in type.Fields)
        {
            if (_stopped) break;
            var value = ReadValue(field.Name, field.Type, 1);
            if (value is not null) children.Add(value);
        }
        return new AssetValue(name, AssetKind.Struct, type.Name, null, children, _notes.ToList());
    }

    private AssetValue? ReadValue(string name, AssetType type, int depth)
    {
        if (_stopped) return null;
        if (depth > MaxDepth)
        {
            Stop($"depth limit {MaxDepth} reached at {name}");
            return null;
        }

        switch (type.Kind)
        {
            case AssetKind.Unknown:
                Stop($"{name} ({type.Name}) has no known serialized layout");
                return null;
            case AssetKind.Struct:
                return ReadStruct(name, type, depth);
            case AssetKind.PPtr:
                return ReadPPtr(name, type);
            case AssetKind.Array:
                return ReadArray(name, type, depth);
            case AssetKind.String:
                return ReadString(name, type);
            default:
                return ReadPrimitive(name, type);
        }
    }

    private AssetValue? ReadStruct(string name, AssetType type, int depth)
    {
        var children = new List<AssetValue>();
        foreach (var field in type.Fields)
        {
            if (_stopped) break;
            var value = ReadValue(field.Name, field.Type, depth + 1);
            if (value is not null) children.Add(value);
        }
        return new AssetValue(name, AssetKind.Struct, type.Name, null, children);
    }

    private AssetValue? ReadPPtr(string name, AssetType type)
    {
        if (!Take(4, out var fileId) || !Take(8, out var pathId)) return null;
        var value = new Dictionary<string, object?> { ["fileId"] = (int)ReadUInt32(fileId), ["pathId"] = (long)ReadUInt64(pathId) };
        return new AssetValue(name, AssetKind.PPtr, type.Name, value, null);
    }

    private AssetValue? ReadArray(string name, AssetType type, int depth)
    {
        if (!Take(4, out var countBytes)) return null;
        int count = (int)ReadUInt32(countBytes);
        if (count < 0 || count > RemainingBytes)
        {
            Stop($"array length {count} is larger than the bytes left at {name}");
            return null;
        }

        var element = type.Element!;
        var children = new List<AssetValue>(count);
        for (int i = 0; i < count && !_stopped; i++)
        {
            var value = ReadValue($"[{i}]", element, depth + 1);
            if (value is not null) children.Add(value);
        }
        Align();
        return new AssetValue(name, AssetKind.Array, type.Name, null, children);
    }

    private AssetValue? ReadString(string name, AssetType type)
    {
        if (!Take(4, out var lengthBytes)) return null;
        int length = (int)ReadUInt32(lengthBytes);
        if (length < 0 || length > RemainingBytes)
        {
            Stop($"string length {length} is larger than the bytes left at {name}");
            return null;
        }
        if (!Take(length, out var text, swap: false)) return null;
        Align();
        return new AssetValue(name, AssetKind.String, type.Name, Encoding.UTF8.GetString(text), null);
    }

    private AssetValue? ReadPrimitive(string name, AssetType type)
    {
        int size = SizeOf(type.Kind);
        if (!Take(size, out var bytes)) return null;
        object value = type.Kind switch
        {
            AssetKind.Bool => bytes[0] != 0,
            AssetKind.I8 => (sbyte)bytes[0],
            AssetKind.U8 => bytes[0],
            AssetKind.I16 => (short)ReadUInt16(bytes),
            AssetKind.U16 => ReadUInt16(bytes),
            AssetKind.I32 => (int)ReadUInt32(bytes),
            AssetKind.U32 => ReadUInt32(bytes),
            AssetKind.I64 => (long)ReadUInt64(bytes),
            AssetKind.U64 => ReadUInt64(bytes),
            AssetKind.F32 => BitConverter.Int32BitsToSingle((int)ReadUInt32(bytes)),
            _ => BitConverter.Int64BitsToDouble((long)ReadUInt64(bytes)),
        };
        if (type.Kind is AssetKind.Bool or AssetKind.I8 or AssetKind.U8 or AssetKind.I16 or AssetKind.U16) Align();
        return new AssetValue(name, type.Kind, type.Name, value, null);
    }

    private int RemainingBytes => _data.Length - _pos;

    private bool Take(int count, out byte[] bytes, bool swap = true)
    {
        bytes = Array.Empty<byte>();
        if (count < 0 || count > RemainingBytes)
        {
            Stop($"needs {count} bytes, {RemainingBytes} left");
            return false;
        }
        bytes = _data.Span.Slice(_pos, count).ToArray();
        if (swap && _bigEndian) Array.Reverse(bytes);
        _pos += count;
        return true;
    }

    private void Align()
    {
        int padded = (_pos + 3) & ~3;
        if (padded > _data.Length)
        {
            _pos = _data.Length;
            return;
        }
        _pos = padded;
    }

    private void Stop(string reason)
    {
        _notes.Add($"offset {_pos}: {reason}; decoding stopped");
        _stopped = true;
    }

    private static int SizeOf(AssetKind kind) => kind switch
    {
        AssetKind.Bool or AssetKind.I8 or AssetKind.U8 => 1,
        AssetKind.I16 or AssetKind.U16 => 2,
        AssetKind.I32 or AssetKind.U32 or AssetKind.F32 => 4,
        _ => 8,
    };

    private static uint ReadUInt32(byte[] bytes) => BinaryPrimitives.ReadUInt32LittleEndian(bytes);

    private static ushort ReadUInt16(byte[] bytes) => BinaryPrimitives.ReadUInt16LittleEndian(bytes);

    private static ulong ReadUInt64(byte[] bytes) => BinaryPrimitives.ReadUInt64LittleEndian(bytes);
}
