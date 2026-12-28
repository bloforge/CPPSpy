using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace CppSpy.Core.Il2Cpp;

public sealed class CustomAttributeAnalyzer
{
    private const byte SystemTypeCode = 0xFF;
    internal const string EmptyArray = "new[] {  }";

    private readonly Il2CppProgram _p;
    private readonly Constants _consts;
    private readonly Dictionary<uint, (int Start, int End)> _blobs = new();
    private readonly Dictionary<(int Image, uint Token), (int Start, int End)> _imageBlobs = new();
    private readonly LegacyAttributeTable? _legacy;
    private readonly bool _mustParse;

    public CustomAttributeAnalyzer(Il2CppProgram program, Constants consts, bool mustParse = false)
    {
        _p = program;
        _consts = consts;
        _mustParse = mustParse;
        if (program.Meta.Version < 29) _legacy = LegacyAttributeTable.Read(program.Meta.Data, program.Meta.Version, program.Meta.Images);
        else IndexBlobs();
    }

    public IReadOnlyList<string> Describe(uint token) => Describe(token, -1);

    public IReadOnlyList<string> Describe(uint token, int imageIndex)
    {
        if (_legacy is not null) return DescribeLegacy(_legacy, token, imageIndex);
        if (!(imageIndex < 0 ? _blobs.TryGetValue(token, out var blob) : _imageBlobs.TryGetValue((imageIndex, token), out blob)) || blob.End <= blob.Start) return [];

        using var stream = new MemoryStream(_p.Meta.Data, blob.Start, blob.End - blob.Start, writable: false);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (!TryReadConstructors(reader, out uint[] constructors)) return [];

        var lines = new List<string>();
        bool readable = true;
        foreach (uint constructor in constructors)
        {
            if (constructor >= _p.Methods.Length)
            {
                readable = false;
                continue;
            }

            var method = _p.Methods[constructor];
            string name = AttributeName(method.TypeIndex);
            if (readable)
            {
                try
                {
                    lines.Add($"[{name}{ReadArguments(reader, method)}]");
                    continue;
                }
                catch (Exception exception) when (exception is IOException or NotSupportedException or InvalidDataException or IndexOutOfRangeException)
                {
                    readable = false;
                }
            }
            lines.Add($"[{name}]");
        }
        return lines;
    }

    private List<string> DescribeLegacy(LegacyAttributeTable table, uint token, int imageIndex)
    {
        var lines = new List<string>();
        foreach (int typeIndex in table.TypesOf(imageIndex, token))
        {
            var type = _p.TypeTable.Get(typeIndex);
            if (type.TypeDef < 0 || type.TypeDef >= _p.Types.Length) continue;
            lines.Add($"[{AttributeName(type.TypeDef)}]");
        }
        return lines;
    }

    private void IndexBlobs()
    {
        var meta = _p.Meta;
        if (meta.AttributeDataRangeSize < 8) return;
        if ((long)meta.AttributeDataRangeOffset + meta.AttributeDataRangeSize > meta.Data.Length) return;

        int count = meta.AttributeDataRangeSize / 8;
        var entries = new (uint Token, int Start)[count];
        for (int i = 0; i < count; i++)
        {
            int at = meta.AttributeDataRangeOffset + i * 8;
            entries[i] = (BinaryPrimitives.ReadUInt32LittleEndian(meta.Data.AsSpan(at)), (int)BinaryPrimitives.ReadUInt32LittleEndian(meta.Data.AsSpan(at + 4)));
        }

        var ends = new int[count];
        int end = meta.AttributeDataSize;
        for (int i = count - 1; i >= 0; i--)
        {
            ends[i] = end;
            _blobs.TryAdd(entries[i].Token, (meta.AttributeDataOffset + entries[i].Start, meta.AttributeDataOffset + end));
            end = entries[i].Start;
        }

        foreach (var (image, index) in ImageEntries(meta.Images, count))
            _imageBlobs.TryAdd((image, entries[index].Token), (meta.AttributeDataOffset + entries[index].Start, meta.AttributeDataOffset + ends[index]));
    }

    internal static IEnumerable<(int Image, int Index)> ImageEntries(IReadOnlyList<ImageDef> images, int entryCount)
    {
        for (int image = 0; image < images.Count; image++)
        {
            var definition = images[image];
            if (definition.CustomAttributeStart < 0 || (long)definition.CustomAttributeStart + definition.CustomAttributeCount > entryCount) continue;
            for (int k = 0; k < definition.CustomAttributeCount; k++) yield return (image, definition.CustomAttributeStart + k);
        }
    }

    private string ReadArguments(BinaryReader reader, MethodInfo constructor)
    {
        uint positional = ReadCompressedUint(reader);
        uint fields = ReadCompressedUint(reader);
        uint properties = ReadCompressedUint(reader);

        var parts = new List<string>();
        for (uint i = 0; i < positional; i++) parts.Add(ReadValue(reader));
        if (positional > 0) TrimEmptyParams(parts, EndsWithArrayParameter(constructor, (int)positional));
        for (uint i = 0; i < fields; i++)
        {
            string value = ReadValue(reader);
            parts.Add($"{ReadMemberName(reader, constructor, property: false)} = {value}");
        }
        for (uint i = 0; i < properties; i++)
        {
            string value = ReadValue(reader);
            parts.Add($"{ReadMemberName(reader, constructor, property: true)} = {value}");
        }
        return parts.Count == 0 ? "" : $"({string.Join(", ", parts)})";
    }

    internal static void TrimEmptyParams(List<string> positional, bool endsWithArray)
    {
        if (endsWithArray && positional.Count > 0 && positional[^1] == EmptyArray) positional.RemoveAt(positional.Count - 1);
    }

    private bool EndsWithArrayParameter(MethodInfo constructor, int positional)
    {
        if (constructor.Def.ParameterCount != positional) return false;
        int index = constructor.Def.ParameterStart + positional - 1;
        return index >= 0 && index < _p.Meta.Parameters.Length && _p.TypeTable.Get(_p.Meta.Parameters[index].TypeIndex).Code == Et.SzArray;
    }

    private string ReadValue(BinaryReader reader) => ReadPayload(reader, reader.ReadByte());

    private string ReadPayload(BinaryReader reader, byte code)
    {
        switch (code)
        {
            case Et.Boolean: return reader.ReadByte() != 0 ? "true" : "false";
            case Et.Char: return FormatChar((char)reader.ReadUInt16());
            case Et.I1: return reader.ReadSByte().ToString(CultureInfo.InvariantCulture);
            case Et.U1: return reader.ReadByte().ToString(CultureInfo.InvariantCulture);
            case Et.I2: return reader.ReadInt16().ToString(CultureInfo.InvariantCulture);
            case Et.U2: return reader.ReadUInt16().ToString(CultureInfo.InvariantCulture);
            case Et.I4: return ReadCompressedInt(reader).ToString(CultureInfo.InvariantCulture);
            case Et.U4: return ReadCompressedUint(reader).ToString(CultureInfo.InvariantCulture);
            case Et.I8: return reader.ReadInt64().ToString(CultureInfo.InvariantCulture);
            case Et.U8: return reader.ReadUInt64().ToString(CultureInfo.InvariantCulture);
            case Et.R4: return reader.ReadSingle().ToString("R", CultureInfo.InvariantCulture);
            case Et.R8: return reader.ReadDouble().ToString("R", CultureInfo.InvariantCulture);
            case Et.String: return ReadString(reader);
            case Et.Enum: return ReadEnum(reader);
            case Et.SzArray: return ReadArray(reader);
            case SystemTypeCode: return ReadSystemType(reader);
            default: throw new NotSupportedException($"attribute value type 0x{code:X2} is not supported");
        }
    }

    private static string FormatChar(char value) =>
        char.IsControl(value) || value is '\'' or '\\' ? $"'\\u{(int)value:X4}'" : $"'{value}'";

    private static string ReadString(BinaryReader reader)
    {
        int length = ReadCompressedInt(reader);
        if (length < 0) return "null";
        if (length > reader.BaseStream.Length - reader.BaseStream.Position) throw new InvalidDataException("attribute string runs past the blob");

        string text = Encoding.UTF8.GetString(reader.ReadBytes(length));
        return QuoteString(text);
    }

    internal static string QuoteString(string text)
    {
        var builder = new StringBuilder(text.Length + 2).Append('"');
        foreach (char c in text)
        {
            switch (c)
            {
                case '\\': builder.Append("\\\\"); break;
                case '"': builder.Append("\\\""); break;
                case '\n': builder.Append("\\n"); break;
                case '\r': builder.Append("\\r"); break;
                case '\t': builder.Append("\\t"); break;
                default:
                    if (char.IsControl(c) || c is '\u2028' or '\u2029') builder.Append($"\\u{(int)c:X4}");
                    else builder.Append(c);
                    break;
            }
        }
        return builder.Append('"').ToString();
    }

    private string ReadEnum(BinaryReader reader)
    {
        var enumType = _p.TypeTable.Get(ReadCompressedInt(reader));
        if (enumType.TypeDef < 0) throw new NotSupportedException("enum type is not in the metadata");

        string value = ReadPayload(reader, _consts.UnderlyingCode(enumType.TypeDef));
        return $"({TypeName(enumType.TypeDef)}){value}";
    }

    private string ReadArray(BinaryReader reader)
    {
        int length = ReadCompressedInt(reader);
        if (length < 0) return "null";
        if (length > reader.BaseStream.Length - reader.BaseStream.Position) throw new InvalidDataException("attribute array runs past the blob");

        byte elementCode = reader.ReadByte();
        string? enumName = null;
        if (elementCode == Et.Enum)
        {
            var enumType = _p.TypeTable.Get(ReadCompressedInt(reader));
            if (enumType.TypeDef < 0) throw new NotSupportedException("enum type is not in the metadata");
            elementCode = _consts.UnderlyingCode(enumType.TypeDef);
            enumName = TypeName(enumType.TypeDef);
        }
        if (reader.ReadBoolean()) throw new NotSupportedException("type-prefixed array elements are not supported");

        var elements = new List<string>(length);
        for (int i = 0; i < length; i++)
        {
            string element = ReadPayload(reader, elementCode);
            elements.Add(enumName is null ? element : $"({enumName}){element}");
        }
        return $"new[] {{ {string.Join(", ", elements)} }}";
    }

    private string ReadSystemType(BinaryReader reader)
    {
        int typeIndex = ReadCompressedInt(reader);
        if (typeIndex < 0) return "null";

        var type = _p.TypeTable.Get(typeIndex);
        if (type.TypeDef < 0) throw new NotSupportedException("typeof target is not a type in the metadata");
        return $"typeof({TypeName(type.TypeDef)})";
    }

    private string ReadMemberName(BinaryReader reader, MethodInfo constructor, bool property)
    {
        int index = ReadCompressedInt(reader);
        int typeDef = constructor.TypeIndex;
        if (index < 0)
        {
            typeDef = (int)ReadCompressedUint(reader);
            index = -(index + 1);
        }
        if (typeDef < 0 || typeDef >= _p.Types.Length) throw new InvalidDataException("member type is out of range");

        var definition = _p.Meta.Types[typeDef];
        if (property)
        {
            if (index < 0 || index >= definition.PropertyCount) throw new InvalidDataException("property index is out of range");
            return _p.Names.Property(definition.PropertyStart + index);
        }

        var fields = _p.TypeFields(typeDef).ToList();
        if (index < 0 || index >= fields.Count) throw new InvalidDataException("field index is out of range");
        return _p.FieldDisplayName(fields[index]);
    }

    private string AttributeName(int typeDef)
    {
        const string suffix = "Attribute";
        string name = TypeName(typeDef);
        return name.EndsWith(suffix, StringComparison.Ordinal) && name.Length > suffix.Length ? name[..^suffix.Length] : name;
    }

    private string TypeName(int typeDef)
    {
        string name = _p.Names.OverrideType(typeDef) ?? _p.Types[typeDef].Name;
        return _mustParse ? CSharpIdentifier.Written(name, mustParse: true) : name;
    }

    internal static bool TryReadConstructors(BinaryReader reader, out uint[] constructors)
    {
        constructors = [];
        try
        {
            uint count = ReadCompressedUint(reader);
            if (count > (reader.BaseStream.Length - reader.BaseStream.Position) / 4) return false;
            constructors = new uint[count];
            for (int i = 0; i < count; i++) constructors[i] = reader.ReadUInt32();
            return true;
        }
        catch (Exception exception) when (exception is EndOfStreamException)
        {
            return false;
        }
    }

    private static uint ReadCompressedUint(BinaryReader reader)
    {
        byte first = reader.ReadByte();
        if (first < 0x80) return first;
        return first switch
        {
            0xFF => uint.MaxValue,
            0xFE => uint.MaxValue - 1,
            0xF0 => reader.ReadUInt32(),
            _ when (first & 0xC0) == 0xC0 => (uint)((first & 0x3F) << 24) | (uint)(reader.ReadByte() << 16) | (uint)(reader.ReadByte() << 8) | reader.ReadByte(),
            _ => (uint)((first & 0x7F) << 8) | reader.ReadByte(),
        };
    }

    private static int ReadCompressedInt(BinaryReader reader)
    {
        uint value = ReadCompressedUint(reader);
        if (value == uint.MaxValue) return int.MinValue;
        bool negative = (value & 1) == 1;
        value >>= 1;
        return negative ? -(int)(value + 1) : (int)value;
    }
}
