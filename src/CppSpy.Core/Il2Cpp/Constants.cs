using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CppSpy.Core.Il2Cpp;

public sealed class Constants
{
    private readonly Il2CppProgram _p;
    private Dictionary<int, FieldDefault>? _fieldDefaults;
    private Dictionary<int, ParamDefault>? _paramDefaults;
    private Dictionary<(int Type, long Value), string>? _enumNames;

    public Constants(Il2CppProgram program) => _p = program;

    public bool TryFieldDefault(int fieldIndex, out FieldDefault def)
    {
        var map = _fieldDefaults;
        if (map is null) { map = new Dictionary<int, FieldDefault>(); foreach (var defaultValue in _p.Meta.FieldDefaults) map[defaultValue.FieldIndex] = defaultValue; _fieldDefaults = map; }
        return map.TryGetValue(fieldIndex, out def);
    }

    public bool TryParamDefault(int paramIndex, out ParamDefault def)
    {
        var map = _paramDefaults;
        if (map is null) { map = new Dictionary<int, ParamDefault>(); foreach (var defaultValue in _p.Meta.ParamDefaults) map[defaultValue.ParameterIndex] = defaultValue; _paramDefaults = map; }
        return map.TryGetValue(paramIndex, out def);
    }

    public object? Read(TypeRef type, int dataIndex)
    {
        if (dataIndex < 0) return null;
        var blob = _p.Meta.DefaultData;
        if (dataIndex >= blob.Length) return null;
        int pos = dataIndex;
        try
        {
            byte code = type.Code;
            if (code == Et.ValueType && type.TypeDef >= 0 && _p.Types[type.TypeDef].IsEnum)
                code = UnderlyingCode(type.TypeDef);
            switch (code)
            {
                case Et.Boolean: return blob[pos] != 0;
                case Et.U1: return blob[pos];
                case Et.I1: return (sbyte)blob[pos];
                case Et.Char: return (char)BinaryPrimitives.ReadUInt16LittleEndian(blob[pos..]);
                case Et.I2: return BinaryPrimitives.ReadInt16LittleEndian(blob[pos..]);
                case Et.U2: return BinaryPrimitives.ReadUInt16LittleEndian(blob[pos..]);
                case Et.I4: return CompressedInt32(blob, ref pos);
                case Et.U4: return CompressedUInt32(blob, ref pos);
                case Et.I8: return BinaryPrimitives.ReadInt64LittleEndian(blob[pos..]);
                case Et.U8: return BinaryPrimitives.ReadUInt64LittleEndian(blob[pos..]);
                case Et.R4: return BinaryPrimitives.ReadSingleLittleEndian(blob[pos..]);
                case Et.R8: return BinaryPrimitives.ReadDoubleLittleEndian(blob[pos..]);
                case Et.String:
                    {
                        int length = CompressedInt32(blob, ref pos);
                        if (length < 0) return null;
                        return Encoding.UTF8.GetString(blob.Slice(pos, length));
                    }
                default: return null;
            }
        }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    public byte UnderlyingCode(int enumTypeDef)
    {
        var definition = _p.Meta.Types[enumTypeDef];
        for (int i = 0; i < definition.FieldCount; i++)
        {
            int fieldIndex = definition.FieldStart + i;
            if ((_p.FieldAttributes(fieldIndex) & 0x10) != 0) continue;
            return _p.TypeTable.Get(_p.Meta.Fields[fieldIndex].TypeIndex).Code;
        }
        return Et.I4;
    }

    private static uint CompressedUInt32(ReadOnlySpan<byte> bytes, ref int pos)
    {
        byte first = bytes[pos++];
        if ((first & 0x80) == 0) return first;
        if (first == 0xF0) { uint number = BinaryPrimitives.ReadUInt32LittleEndian(bytes[pos..]); pos += 4; return number; }
        if (first == 0xFE) return uint.MaxValue - 1;
        if (first == 0xFF) return uint.MaxValue;
        if ((first & 0xC0) == 0x80) { uint v = ((uint)(first & 0x3F) << 8) | bytes[pos]; pos += 1; return v; }
        if ((first & 0xE0) == 0xC0)
        {
            uint v = ((uint)(first & 0x1F) << 24) | ((uint)bytes[pos] << 16) | ((uint)bytes[pos + 1] << 8) | bytes[pos + 2];
            pos += 3;
            return v;
        }
        throw new ArgumentOutOfRangeException(nameof(bytes), "bad compressed integer");
    }

    private static int CompressedInt32(ReadOnlySpan<byte> bytes, ref int pos)
    {
        uint enc = CompressedUInt32(bytes, ref pos);
        if (enc == uint.MaxValue) return int.MinValue;
        bool negative = (enc & 1) != 0;
        enc >>= 1;
        return negative ? -(int)(enc + 1) : (int)enc;
    }

    public string Format(TypeRef type, object? value)
    {
        if (value is null) return type.Code is Et.String or Et.Class or Et.Object ? "null" : "default";
        if (type.Code == Et.ValueType && type.TypeDef >= 0 && _p.Types[type.TypeDef].IsEnum)
        {
            long number = Convert.ToInt64(value, CultureInfo.InvariantCulture);
            string? member = EnumMember(type.TypeDef, number);
            string typeName = _p.TypeTable.Name(type);
            if (member is not null) return typeName + "." + member;
            return number == 0 ? "default" : $"({typeName}){number}";
        }
        return value switch
        {
            bool boolValue => boolValue ? "true" : "false",
            char charValue => "'" + EscapeChar(charValue) + "'",
            string stringValue => "\"" + EscapeString(stringValue) + "\"",
            float floatValue => float.IsNaN(floatValue) ? "float.NaN" : float.IsPositiveInfinity(floatValue) ? "float.PositiveInfinity" : float.IsNegativeInfinity(floatValue) ? "float.NegativeInfinity"
                       : floatValue.ToString("R", CultureInfo.InvariantCulture) + "f",
            double doubleValue => double.IsNaN(doubleValue) ? "double.NaN" : double.IsPositiveInfinity(doubleValue) ? "double.PositiveInfinity" : double.IsNegativeInfinity(doubleValue) ? "double.NegativeInfinity"
                        : doubleValue.ToString("R", CultureInfo.InvariantCulture),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "null",
        };
    }

    private string? EnumMember(int enumTypeDef, long value)
    {
        lock (this) return EnumMemberLocked(enumTypeDef, value);
    }

    private string? EnumMemberLocked(int enumTypeDef, long value)
    {
        _enumNames ??= new();
        if (!_enumNames.TryGetValue((enumTypeDef, value), out var name))
        {
            name = null;
            var definition = _p.Meta.Types[enumTypeDef];
            var under = new TypeRef { Code = UnderlyingCode(enumTypeDef) };
            for (int i = 0; i < definition.FieldCount && name is null; i++)
            {
                int fieldIndex = definition.FieldStart + i;
                if ((_p.FieldAttributes(fieldIndex) & 0x40) == 0) continue;
                if (TryFieldDefault(fieldIndex, out var defaultValue) && Read(under, defaultValue.DataIndex) is { } fieldValue &&
                    Convert.ToInt64(fieldValue, CultureInfo.InvariantCulture) == value)
                    name = _p.FieldDisplayName(fieldIndex);
            }
            _enumNames[(enumTypeDef, value)] = name!;
        }
        return name;
    }

    public static string EscapeString(string text)
    {
        var builder = new StringBuilder(text.Length + 8);
        foreach (char c in text) builder.Append(c == '"' ? "\\\"" : EscapeChar(c));
        return builder.ToString();
    }

    private static string EscapeChar(char c) => c switch
    {
        '\\' => "\\\\",
        '\'' => "\\'",
        '\n' => "\\n",
        '\r' => "\\r",
        '\t' => "\\t",
        '\0' => "\\0",
        '\a' => "\\a",
        '\b' => "\\b",
        '\f' => "\\f",
        '\v' => "\\v",
        < ' ' => $"\\u{(int)c:X4}",
        _ => c.ToString(),
    };
}
