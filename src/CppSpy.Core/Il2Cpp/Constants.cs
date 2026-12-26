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

    private const string StaticArrayPrefix = "__StaticArrayInitTypeSize=";

    public byte[]? StaticArrayInitialValue(int fieldIndex, TypeRef type)
    {
        if (type.Code != Et.ValueType || type.TypeDef < 0 || type.TypeDef >= _p.Types.Length) return null;
        string name = _p.Types[type.TypeDef].Name;
        if (!name.StartsWith(StaticArrayPrefix, StringComparison.Ordinal) || !int.TryParse(name.AsSpan(StaticArrayPrefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int length) || length <= 0) return null;
        if (!TryFieldDefault(fieldIndex, out var defaultValue) || defaultValue.DataIndex < 0) return null;
        var blob = _p.Meta.DefaultData;
        if (defaultValue.DataIndex > blob.Length - length) return null;
        return blob.Slice(defaultValue.DataIndex, length).ToArray();
    }

    public static string FormatStaticArray(byte[] data)
    {
        if (TryAscendingInt32Array(data, out var ints)) return "new int[] { " + string.Join(", ", ints) + " }";
        return "new byte[] { " + string.Join(", ", data.Select(b => "0x" + b.ToString("X2", CultureInfo.InvariantCulture))) + " }";
    }

    private static bool TryAscendingInt32Array(byte[] data, out int[] ints)
    {
        ints = [];
        if (data.Length < sizeof(int) * 8 || data.Length % sizeof(int) != 0) return false;
        var values = new int[data.Length / sizeof(int)];
        int previous = -1;
        for (int i = 0; i < values.Length; i++)
        {
            int value = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(i * sizeof(int)));
            if (i == 0 && value != 0) return false;
            if (value <= previous) return false;
            previous = value;
            values[i] = value;
        }
        ints = values;
        return true;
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
                case Et.I4: return TryCompressedInt32(blob, ref pos, out int integer) ? integer : null;
                case Et.U4: return TryCompressedUInt32(blob, ref pos, out uint unsignedInteger) ? unsignedInteger : null;
                case Et.I8: return BinaryPrimitives.ReadInt64LittleEndian(blob[pos..]);
                case Et.U8: return BinaryPrimitives.ReadUInt64LittleEndian(blob[pos..]);
                case Et.R4: return BinaryPrimitives.ReadSingleLittleEndian(blob[pos..]);
                case Et.R8: return BinaryPrimitives.ReadDoubleLittleEndian(blob[pos..]);
                case Et.String:
                    {
                        if (!TryCompressedInt32(blob, ref pos, out int length) || length < 0) return null;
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

    internal static bool TryCompressedUInt32(ReadOnlySpan<byte> bytes, ref int pos, out uint value)
    {
        value = 0;
        if (pos < 0 || pos >= bytes.Length) return false;
        byte first = bytes[pos++];
        if ((first & 0x80) == 0)
        {
            value = first;
            return true;
        }
        if (first == 0xF0)
        {
            if (bytes.Length - pos < 4) return false;
            value = BinaryPrimitives.ReadUInt32LittleEndian(bytes[pos..]);
            pos += 4;
            return true;
        }
        if (first == 0xFE)
        {
            value = uint.MaxValue - 1;
            return true;
        }
        if (first == 0xFF)
        {
            value = uint.MaxValue;
            return true;
        }
        if ((first & 0xC0) == 0x80)
        {
            if (bytes.Length - pos < 1) return false;
            value = ((uint)(first & 0x3F) << 8) | bytes[pos];
            pos += 1;
            return true;
        }
        if ((first & 0xE0) == 0xC0)
        {
            if (bytes.Length - pos < 3) return false;
            value = ((uint)(first & 0x1F) << 24) | ((uint)bytes[pos] << 16) | ((uint)bytes[pos + 1] << 8) | bytes[pos + 2];
            pos += 3;
            return true;
        }
        return false;
    }

    internal static bool TryCompressedInt32(ReadOnlySpan<byte> bytes, ref int pos, out int value)
    {
        value = 0;
        if (!TryCompressedUInt32(bytes, ref pos, out uint enc)) return false;
        if (enc == uint.MaxValue)
        {
            value = int.MinValue;
            return true;
        }
        bool negative = (enc & 1) != 0;
        enc >>= 1;
        value = negative ? -(int)(enc + 1) : (int)enc;
        return true;
    }

    public string Format(TypeRef type, object? value)
    {
        if (value is null) return type.Code is Et.String or Et.Class or Et.Object ? "null" : "default";
        if (type.Code == Et.ValueType && type.TypeDef >= 0 && _p.Types[type.TypeDef].IsEnum)
        {
            long number = EnumBits(value);
            string? member = EnumMember(type.TypeDef, number);
            string typeName = _p.TypeTable.Name(type);
            if (member is not null) return typeName + "." + member;
            if (FlagNames(number, EnumFlagMembers(type.TypeDef)) is { } flags) return string.Join(" | ", flags.Select(flag => typeName + "." + flag));
            return number == 0 ? "default" : EnumCast(typeName, Convert.ToString(value, CultureInfo.InvariantCulture) ?? "0");
        }
        return value switch
        {
            bool boolValue => boolValue ? "true" : "false",
            char charValue => CharLiteral(charValue),
            string stringValue => "\"" + EscapeString(stringValue) + "\"",
            float floatValue => float.IsNaN(floatValue) ? "float.NaN" : float.IsPositiveInfinity(floatValue) ? "float.PositiveInfinity" : float.IsNegativeInfinity(floatValue) ? "float.NegativeInfinity"
                       : floatValue.ToString("R", CultureInfo.InvariantCulture) + "f",
            double doubleValue => double.IsNaN(doubleValue) ? "double.NaN" : double.IsPositiveInfinity(doubleValue) ? "double.PositiveInfinity" : double.IsNegativeInfinity(doubleValue) ? "double.NegativeInfinity"
                        : DoubleLiteral(doubleValue),
            IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
            _ => value.ToString() ?? "null",
        };
    }

    public long? EnumValue(int enumTypeDef, string member)
    {
        var definition = _p.Meta.Types[enumTypeDef];
        var under = new TypeRef { Code = UnderlyingCode(enumTypeDef) };
        for (int i = 0; i < definition.FieldCount; i++)
        {
            int fieldIndex = definition.FieldStart + i;
            if ((_p.FieldAttributes(fieldIndex) & 0x40) == 0 || _p.FieldDisplayName(fieldIndex) != member) continue;
            if (TryFieldDefault(fieldIndex, out var defaultValue) && Read(under, defaultValue.DataIndex) is { } fieldValue)
                return EnumBits(fieldValue);
        }
        return null;
    }

    internal static long EnumBits(object value) =>
        value is ulong unsigned ? unchecked((long)unsigned) : Convert.ToInt64(value, CultureInfo.InvariantCulture);

    internal static IReadOnlyList<string>? FlagNames(long value, IEnumerable<(string Name, long Bits)> members)
    {
        if (value <= 0) return null;
        var names = new List<string>();
        long rest = value;
        foreach (var (name, bits) in members)
        {
            if (bits <= 0 || (bits & (bits - 1)) != 0 || (bits & ~value) != 0 || (rest & bits) == 0) continue;
            names.Add(name);
            rest &= ~bits;
        }
        return rest == 0 && names.Count > 1 ? names : null;
    }

    internal static string? FloatLimitName(double value, bool isDouble) => (isDouble, value) switch
    {
        (false, _) when value == float.MaxValue => "float.MaxValue",
        (false, _) when value == float.MinValue => "float.MinValue",
        (true, _) when value == double.MaxValue => "double.MaxValue",
        (true, _) when value == double.MinValue => "double.MinValue",
        _ => null,
    };

    private List<(string Name, long Bits)> EnumFlagMembers(int enumTypeDef)
    {
        var definition = _p.Meta.Types[enumTypeDef];
        var under = new TypeRef { Code = UnderlyingCode(enumTypeDef) };
        var members = new List<(string Name, long Bits)>();
        for (int i = 0; i < definition.FieldCount; i++)
        {
            int fieldIndex = definition.FieldStart + i;
            if ((_p.FieldAttributes(fieldIndex) & 0x40) == 0) continue;
            if (TryFieldDefault(fieldIndex, out var defaultValue) && Read(under, defaultValue.DataIndex) is { } fieldValue)
                members.Add((_p.FieldDisplayName(fieldIndex), EnumBits(fieldValue)));
        }
        return members;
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
                    EnumBits(fieldValue) == value)
                    name = _p.FieldDisplayName(fieldIndex);
            }
            _enumNames[(enumTypeDef, value)] = name!;
        }
        return name;
    }

    public static string EscapeString(string text)
    {
        var builder = new StringBuilder(text.Length + 8);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (char.IsSurrogate(c) && !IsPaired(text, i)) builder.Append($"\\u{(int)c:X4}");
            else builder.Append(c == '"' ? "\\\"" : EscapeChar(c));
        }
        return builder.ToString();
    }

    private static bool IsPaired(string text, int index) => char.IsHighSurrogate(text[index])
        ? index + 1 < text.Length && char.IsLowSurrogate(text[index + 1])
        : index > 0 && char.IsHighSurrogate(text[index - 1]);

    internal static string DoubleLiteral(double value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') ? text : text + ".0";
    }

    internal static string EnumCast(string typeName, string number) => number.StartsWith('-') ? $"({typeName})({number})" : $"({typeName}){number}";

    internal static string CharLiteral(char c) => char.IsSurrogate(c) ? $"'\\u{(int)c:X4}'" : "'" + EscapeChar(c) + "'";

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
        < ' ' or '\u0085' or '\u2028' or '\u2029' => $"\\u{(int)c:X4}",
        _ => c.ToString(),
    };
}
