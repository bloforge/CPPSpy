using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Metadata;

public sealed class MetadataWriter
{
    private readonly int _version;
    private readonly List<byte>[] _tables;
    private readonly int[] _counts;
    private int _emptyString = -1;
    private int _typeBase = -1, _fieldBase, _methodBase, _parameterBase;

    private MetadataWriter(int version, List<byte>[] tables, int[] counts)
    {
        _version = version;
        _tables = tables;
        _counts = counts;
    }

    public int Version => _version;
    public int TypeCount => Entries(MetadataLayout.TypeDefinitionsSlot);
    public int MethodCount => Entries(MetadataLayout.MethodsSlot);
    public int FieldCount => Entries(MetadataLayout.FieldsSlot);
    public int ParameterCount => Entries(MetadataLayout.ParametersSlot);
    public int ImageCount => Entries(MetadataLayout.ImagesSlot);

    public static Result<MetadataWriter> Open(byte[] data)
    {
        if (data.Length < 8)
            return Result<MetadataWriter>.Fail($"file is too small to be global-metadata.dat: {data.Length} bytes");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data) != MetadataParser.Sanity)
            return Result<MetadataWriter>.Fail("metadata is not a standard global-metadata.dat; decrypt it before writing");
        int version = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (!MetadataLayout.Supports(version))
            return Result<MetadataWriter>.Fail($"writing metadata version {version} is not supported; versions 27 to 39 and 104 to 108 are");
        int slots = MetadataLayout.SlotCount(version), entry = MetadataLayout.EntrySize(version);
        if (data.Length < MetadataLayout.HeaderSize(version))
            return Result<MetadataWriter>.Fail($"metadata header of version {version} is truncated");

        var tables = new List<byte>[slots];
        var counts = new int[slots];
        for (int slot = 0; slot < slots; slot++)
        {
            int at = 8 + slot * entry;
            long offset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at)), size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 4));
            if (offset < 0 || size < 0 || offset + size > data.Length)
                return Result<MetadataWriter>.Fail($"table {slot} (offset {offset}, size {size}) lies outside the file");
            tables[slot] = new List<byte>(data[(int)offset..(int)(offset + size)]);
            int stride = MetadataLayout.Stride(version, slot);
            counts[slot] = MetadataLayout.Packed(version) ? BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(at + 8)) : stride > 0 ? (int)size / stride : 0;
        }

        var parsed = MetadataParser.Parse(data);
        if (!parsed.IsOk) return Result<MetadataWriter>.Fail(parsed.Error!);
        return Result<MetadataWriter>.Ok(new MetadataWriter(version, tables, counts));
    }

    public Result<int> AddImage(string name)
    {
        if (!ValidName(name)) return Result<int>.Fail("image name is empty or has a null character");
        if (ImageNames().Contains(name, StringComparer.Ordinal)) return Result<int>.Fail($"an image named {name} already exists");

        int imageIndex = ImageCount, assemblyIndex = Entries(MetadataLayout.AssembliesSlot);
        _typeBase = TypeCount;
        _fieldBase = FieldCount;
        _methodBase = MethodCount;
        _parameterBase = ParameterCount;
        string assemblyName = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        int nameIndex = AddString(name), assemblyNameIndex = AddString(assemblyName), empty = EmptyString();
        var widths = Widths();
        int typeStart = TypeCount;

        AppendEntry(MetadataLayout.ImagesSlot, Record(w =>
        {
            w.Write(nameIndex);
            w.Write(assemblyIndex);
            WriteIndex(w, typeStart, widths.TypeDef);
            w.Write(0u);
            WriteIndex(w, 0, widths.TypeDef);
            w.Write(0u);
            WriteIndex(w, -1, widths.Method);
            w.Write(MetadataLayout.ImageToken | (uint)(imageIndex + 1));
            w.Write(0);
            w.Write(0u);
            if (_version >= 108) w.Write(new byte[16 + widths.TypeDef]);
        }));
        AppendEntry(MetadataLayout.AssembliesSlot, Record(w =>
        {
            w.Write(imageIndex);
            w.Write(MetadataLayout.AssemblyToken | (uint)(assemblyIndex + 1));
            if (_version >= 38) w.Write(0u);
            w.Write(0);
            w.Write(0);
            w.Write(assemblyNameIndex);
            w.Write(empty);
            w.Write(empty);
            w.Write(0u);
            w.Write(0);
            w.Write(0u);
            w.Write(0);
            w.Write(0);
            w.Write(0);
            w.Write(0);
            w.Write((ulong)0);
        }));
        return Result<int>.Ok(imageIndex);
    }

    public Result<ScriptTypeWrite> AddType(int imageIndex, ScriptTypeSpec spec)
    {
        if (imageIndex < 0 || imageIndex >= ImageCount) return Result<ScriptTypeWrite>.Fail("image index is outside the image table");
        if (!ValidName(spec.Name) || spec.Namespace.Contains('\0')) return Result<ScriptTypeWrite>.Fail("type name is empty or has a null character");
        if (spec.ParentIndex < -1 || spec.ParentIndex >= TypeCount) return Result<ScriptTypeWrite>.Fail("parent type is outside the type table");
        if (spec.ByvalTypeIndex < 0) return Result<ScriptTypeWrite>.Fail($"type {spec.Name} has no il2cpp type index");
        var (imageTypeStart, imageTypeCount) = ReadImageRange(imageIndex);
        if (imageIndex != ImageCount - 1 || imageTypeStart + imageTypeCount != TypeCount)
            return Result<ScriptTypeWrite>.Fail("types can only be added to the newest image");
        if (_typeBase < 0) return Result<ScriptTypeWrite>.Fail("the image was not added by this writer");
        if (FirstInvalidMember(spec) is { } problem) return Result<ScriptTypeWrite>.Fail(problem);
        int parameterTotal = spec.Methods.Sum(method => method.Parameters.Count);
        var widths = Widths();
        if (Widths(1, spec.Fields.Count, spec.Methods.Count, parameterTotal) != widths)
            return Result<ScriptTypeWrite>.Fail("adding this type would widen an index in the metadata, which is not supported");

        int typeIndex = TypeCount, fieldStart = FieldCount, methodStart = MethodCount;
        var fieldIndexes = new List<int>();
        foreach (var field in spec.Fields)
        {
            int nameIndex = AddString(field.Name), fieldIndex = FieldCount;
            AppendEntry(MetadataLayout.FieldsSlot, Record(w =>
            {
                w.Write(nameIndex);
                WriteIndex(w, field.TypeIndex, widths.Type);
                w.Write(MetadataLayout.FieldToken | (uint)(fieldIndex - _fieldBase + 1));
            }));
            fieldIndexes.Add(fieldIndex);
        }

        var methodIndexes = new List<int>();
        foreach (var method in spec.Methods)
        {
            int nameIndex = AddString(method.Name), paramStart = ParameterCount;
            foreach (var parameter in method.Parameters)
            {
                int paramName = AddString(parameter.Name), paramIndex = ParameterCount;
                AppendEntry(MetadataLayout.ParametersSlot, Record(w =>
                {
                    w.Write(paramName);
                    w.Write(MetadataLayout.ParameterToken | (uint)(paramIndex - _parameterBase + 1));
                    WriteIndex(w, parameter.TypeIndex, widths.Type);
                }));
            }

            int methodIndex = MethodCount;
            AppendEntry(MetadataLayout.MethodsSlot, Record(w =>
            {
                w.Write(nameIndex);
                WriteIndex(w, typeIndex, widths.TypeDef);
                WriteIndex(w, method.ReturnTypeIndex, widths.Type);
                if (_version >= 31) w.Write(0u);
                WriteIndex(w, paramStart, widths.Parameter);
                WriteIndex(w, -1, widths.GenericContainer);
                w.Write(MetadataLayout.MethodToken | (uint)(methodIndex - _methodBase + 1));
                w.Write(method.Flags);
                w.Write((ushort)0);
                w.Write(MetadataLayout.NoSlot);
                w.Write((ushort)method.Parameters.Count);
            }));
            methodIndexes.Add(methodIndex);
        }

        int typeNameIndex = AddString(spec.Name), namespaceIndex = AddString(spec.Namespace);
        AppendEntry(MetadataLayout.TypeDefinitionsSlot, Record(w =>
        {
            w.Write(typeNameIndex);
            w.Write(namespaceIndex);
            WriteIndex(w, spec.ByvalTypeIndex, widths.Type);
            WriteIndex(w, -1, widths.Type);
            WriteIndex(w, spec.ParentIndex, widths.Type);
            if (_version < 35) w.Write(-1);
            WriteIndex(w, -1, widths.GenericContainer);
            w.Write(spec.Flags);
            WriteIndex(w, fieldStart, widths.Field);
            WriteIndex(w, methodStart, widths.Method);
            WriteIndex(w, 0, widths.Event);
            WriteIndex(w, 0, widths.Property);
            WriteIndex(w, 0, widths.NestedType);
            WriteIndex(w, 0, widths.Interface);
            w.Write(0);
            WriteIndex(w, 0, widths.Interface);
            w.Write((ushort)spec.Methods.Count);
            w.Write((ushort)0);
            w.Write((ushort)spec.Fields.Count);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write(0u);
            w.Write(MetadataLayout.TypeToken | (uint)(typeIndex - _typeBase + 1));
        }));

        WriteImageTypeCount(imageIndex, imageTypeCount + 1);
        return Result<ScriptTypeWrite>.Ok(new ScriptTypeWrite(typeIndex, imageIndex, fieldIndexes, methodIndexes));
    }

    public byte[] Build()
    {
        int entry = MetadataLayout.EntrySize(_version), headerSize = MetadataLayout.HeaderSize(_version);
        var header = new byte[headerSize];
        BinaryPrimitives.WriteUInt32LittleEndian(header, MetadataParser.Sanity);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), _version);

        using var body = new MemoryStream();
        int offset = headerSize;
        for (int slot = 0; slot < _tables.Length; slot++)
        {
            var table = _tables[slot];
            int at = 8 + slot * entry;
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(at), offset);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(at + 4), table.Count);
            if (entry == 12) BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(at + 8), _counts[slot]);
            body.Write(CollectionsMarshal.AsSpan(table));
            int padding = (4 - table.Count % 4) % 4;
            body.Write(new byte[padding]);
            offset += table.Count + padding;
        }

        var output = new byte[headerSize + body.Length];
        header.CopyTo(output, 0);
        body.ToArray().CopyTo(output, headerSize);
        return output;
    }

    private IndexWidths Widths(int addTypes = 0, int addFields = 0, int addMethods = 0, int addParameters = 0)
    {
        if (!MetadataLayout.Packed(_version)) return IndexWidths.Fixed;
        int interfaceOffsetCount = Entries(MetadataLayout.InterfaceOffsetsSlot);
        int pairSize = interfaceOffsetCount == 0 ? 8 : _tables[MetadataLayout.Slot(_version, MetadataLayout.InterfaceOffsetsSlot)].Count / interfaceOffsetCount;
        return new IndexWidths(
            Type: pairSize - 4,
            TypeDef: IndexWidths.Of(TypeCount + addTypes),
            GenericContainer: IndexWidths.Of(Entries(MetadataLayout.GenericContainersSlot)),
            Parameter: _version >= 39 ? IndexWidths.Of(ParameterCount + addParameters) : 4,
            Interface: _version >= 104 ? IndexWidths.Of(interfaceOffsetCount) : 4,
            Event: _version >= 104 ? IndexWidths.Of(Entries(MetadataLayout.EventsSlot)) : 4,
            Property: _version >= 104 ? IndexWidths.Of(Entries(MetadataLayout.PropertiesSlot)) : 4,
            NestedType: _version >= 104 ? IndexWidths.Of(Entries(MetadataLayout.NestedTypesSlot)) : 4,
            Method: _version >= 105 ? IndexWidths.Of(MethodCount + addMethods) : 4,
            Field: _version >= 106 ? IndexWidths.Of(FieldCount + addFields) : 4);
    }

    private int ImageStride(IndexWidths widths) => _version < 38
        ? 40
        : 28 + 2 * widths.TypeDef + widths.Method + (_version >= 108 ? 16 + widths.TypeDef : 0);

    private (int TypeStart, int TypeCount) ReadImageRange(int imageIndex)
    {
        var widths = Widths();
        var table = CollectionsMarshal.AsSpan(_tables[MetadataLayout.Slot(_version, MetadataLayout.ImagesSlot)]);
        var span = table.Slice(imageIndex * ImageStride(widths) + 8);
        return (ReadIndex(span, widths.TypeDef), (int)BinaryPrimitives.ReadUInt32LittleEndian(span[widths.TypeDef..]));
    }

    private void WriteImageTypeCount(int imageIndex, int count)
    {
        var widths = Widths();
        var span = CollectionsMarshal.AsSpan(_tables[MetadataLayout.Slot(_version, MetadataLayout.ImagesSlot)]).Slice(imageIndex * ImageStride(widths) + 8 + widths.TypeDef);
        BinaryPrimitives.WriteUInt32LittleEndian(span, (uint)count);
    }

    private static int ReadIndex(ReadOnlySpan<byte> span, int width) => width switch
    {
        1 => span[0] == byte.MaxValue ? -1 : span[0],
        2 => BinaryPrimitives.ReadUInt16LittleEndian(span) == ushort.MaxValue ? -1 : BinaryPrimitives.ReadUInt16LittleEndian(span),
        _ => BinaryPrimitives.ReadInt32LittleEndian(span),
    };

    private static void WriteIndex(BinaryWriter writer, int value, int width)
    {
        switch (width)
        {
            case 1: writer.Write((byte)(value < 0 ? byte.MaxValue : value)); break;
            case 2: writer.Write((ushort)(value < 0 ? ushort.MaxValue : value)); break;
            default: writer.Write(value); break;
        }
    }

    private static string? FirstInvalidMember(ScriptTypeSpec spec)
    {
        if (spec.Fields.FirstOrDefault(field => !ValidName(field.Name) || field.TypeIndex < 0) is not null)
            return "field name is empty or its type has no index";
        foreach (var method in spec.Methods)
        {
            if (!ValidName(method.Name) || method.ReturnTypeIndex < 0) return "method name is empty or its return type has no index";
            if (method.Parameters.FirstOrDefault(p => !ValidName(p.Name) || p.TypeIndex < 0) is not null)
                return "parameter name is empty or its type has no index";
        }
        return null;
    }

    private static bool ValidName(string name) => !string.IsNullOrEmpty(name) && !name.Contains('\0');

    private int Entries(int table) => _counts[MetadataLayout.Slot(_version, table)];

    private int AddString(string text)
    {
        var table = _tables[MetadataLayout.StringSlot];
        int index = table.Count;
        table.AddRange(Encoding.UTF8.GetBytes(text));
        table.Add(0);
        return index;
    }

    private int EmptyString()
    {
        if (_emptyString < 0) _emptyString = AddString(string.Empty);
        return _emptyString;
    }

    private string StringAt(int index)
    {
        var table = CollectionsMarshal.AsSpan(_tables[MetadataLayout.StringSlot]);
        if (index < 0 || index >= table.Length) return string.Empty;
        int end = index;
        while (end < table.Length && table[end] != 0) end++;
        return Encoding.UTF8.GetString(table[index..end]);
    }

    private HashSet<string> ImageNames()
    {
        int stride = ImageStride(Widths());
        var images = _tables[MetadataLayout.Slot(_version, MetadataLayout.ImagesSlot)];
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < ImageCount; i++)
            names.Add(StringAt(BinaryPrimitives.ReadInt32LittleEndian(CollectionsMarshal.AsSpan(images).Slice(i * stride))));
        return names;
    }

    private void AppendEntry(int table, byte[] record)
    {
        _tables[MetadataLayout.Slot(_version, table)].AddRange(record);
        _counts[MetadataLayout.Slot(_version, table)]++;
    }

    private static byte[] Record(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream)) write(writer);
        return stream.ToArray();
    }
}
