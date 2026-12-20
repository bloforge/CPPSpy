using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Scripting.Metadata;

public sealed class MetadataWriter
{
    private readonly int _version;
    private readonly List<byte>[] _tables;
    private int _emptyString = -1;

    private MetadataWriter(int version, List<byte>[] tables)
    {
        _version = version;
        _tables = tables;
    }

    public int Version => _version;
    public int TypeCount => Count(MetadataLayout.TypeDefinitionsSlot, MetadataLayout.TypeDefSize(_version));
    public int MethodCount => Count(MetadataLayout.MethodsSlot, MetadataLayout.MethodDefSize(_version));
    public int FieldCount => Count(MetadataLayout.FieldsSlot, MetadataLayout.FieldSize);
    public int ParameterCount => Count(MetadataLayout.ParametersSlot, MetadataLayout.ParameterSize);
    public int ImageCount => Count(MetadataLayout.ImagesSlot, MetadataLayout.ImageSize);

    public static Result<MetadataWriter> Open(byte[] data)
    {
        if (data.Length < MetadataLayout.HeaderSize)
            return Result<MetadataWriter>.Fail($"file is too small to be global-metadata.dat: {data.Length} bytes");
        if (BinaryPrimitives.ReadUInt32LittleEndian(data) != MetadataParser.Sanity)
            return Result<MetadataWriter>.Fail("metadata is not a standard global-metadata.dat; decrypt it before writing");
        int version = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        if (!MetadataLayout.Supports(version))
            return Result<MetadataWriter>.Fail($"writing metadata version {version} is not supported; versions 27 to 37 are");

        var tables = new List<byte>[MetadataLayout.SlotCount];
        for (int slot = 0; slot < tables.Length; slot++)
        {
            long offset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8 + slot * 8));
            long size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12 + slot * 8));
            if (offset < 0 || size < 0 || offset + size > data.Length)
                return Result<MetadataWriter>.Fail($"table {slot} (offset {offset}, size {size}) lies outside the file");
            tables[slot] = new List<byte>(data[(int)offset..(int)(offset + size)]);
        }

        var parsed = MetadataParser.Parse(data);
        if (!parsed.IsOk) return Result<MetadataWriter>.Fail(parsed.Error!);
        return Result<MetadataWriter>.Ok(new MetadataWriter(version, tables));
    }

    public Result<int> AddImage(string name)
    {
        if (!ValidName(name)) return Result<int>.Fail("image name is empty or has a null character");
        if (ImageNames().Contains(name, StringComparer.Ordinal)) return Result<int>.Fail($"an image named {name} already exists");

        int imageIndex = ImageCount, assemblyIndex = Count(MetadataLayout.AssembliesSlot, MetadataLayout.AssemblySize);
        string assemblyName = name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
        int nameIndex = AddString(name), assemblyNameIndex = AddString(assemblyName), empty = EmptyString();
        int typeStart = TypeCount;

        Append(MetadataLayout.ImagesSlot, Record(w =>
        {
            w.Write(nameIndex);
            w.Write(assemblyIndex);
            w.Write(typeStart);
            w.Write(0u);
            w.Write(0);
            w.Write(0u);
            w.Write(-1);
            w.Write(MetadataLayout.ImageToken | (uint)(imageIndex + 1));
            w.Write(0);
            w.Write(0u);
        }));
        Append(MetadataLayout.AssembliesSlot, Record(w =>
        {
            w.Write(imageIndex);
            w.Write(MetadataLayout.AssemblyToken | (uint)(assemblyIndex + 1));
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
        int imageTypeStart = ReadInt32Field(imageIndex, 8), imageTypeCount = (int)ReadUInt32Field(imageIndex, 12);
        if (imageIndex != ImageCount - 1 || imageTypeStart + imageTypeCount != TypeCount)
            return Result<ScriptTypeWrite>.Fail("types can only be added to the newest image");
        if (FirstInvalidMember(spec) is { } problem) return Result<ScriptTypeWrite>.Fail(problem);

        int typeIndex = TypeCount, fieldStart = FieldCount, methodStart = MethodCount;
        var fieldIndexes = new List<int>();
        foreach (var field in spec.Fields)
        {
            int nameIndex = AddString(field.Name), fieldIndex = FieldCount;
            Append(MetadataLayout.FieldsSlot, Record(w =>
            {
                w.Write(nameIndex);
                w.Write(field.TypeIndex);
                w.Write(MetadataLayout.FieldToken | (uint)(fieldIndex + 1));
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
                Append(MetadataLayout.ParametersSlot, Record(w =>
                {
                    w.Write(paramName);
                    w.Write(MetadataLayout.ParameterToken | (uint)(paramIndex + 1));
                    w.Write(parameter.TypeIndex);
                }));
            }

            int methodIndex = MethodCount;
            Append(MetadataLayout.MethodsSlot, Record(w =>
            {
                w.Write(nameIndex);
                w.Write(typeIndex);
                w.Write(method.ReturnTypeIndex);
                if (_version >= 31) w.Write(0u);
                w.Write(paramStart);
                w.Write(-1);
                w.Write(MetadataLayout.MethodToken | (uint)(methodIndex + 1));
                w.Write(method.Flags);
                w.Write((ushort)0);
                w.Write(MetadataLayout.NoSlot);
                w.Write((ushort)method.Parameters.Count);
            }));
            methodIndexes.Add(methodIndex);
        }

        int typeNameIndex = AddString(spec.Name), namespaceIndex = AddString(spec.Namespace);
        int methodCount = spec.Methods.Count, fieldCount = spec.Fields.Count;
        Append(MetadataLayout.TypeDefinitionsSlot, Record(w =>
        {
            w.Write(typeNameIndex);
            w.Write(namespaceIndex);
            w.Write(spec.ByvalTypeIndex);
            w.Write(-1);
            w.Write(spec.ParentIndex);
            if (_version < 35) w.Write(-1);
            w.Write(-1);
            w.Write(spec.Flags);
            w.Write(fieldStart);
            w.Write(methodStart);
            w.Write(Count(MetadataLayout.EventsSlot, MetadataLayout.EventSize));
            w.Write(Count(MetadataLayout.PropertiesSlot, MetadataLayout.PropertySize));
            w.Write(Count(MetadataLayout.NestedTypesSlot, MetadataLayout.NestedTypeSize));
            w.Write(Count(MetadataLayout.InterfacesSlot, MetadataLayout.InterfaceSize));
            w.Write(Count(MetadataLayout.VtableSlot, MetadataLayout.VtableSize));
            w.Write(Count(MetadataLayout.InterfaceOffsetsSlot, MetadataLayout.InterfaceOffsetSize));
            w.Write((ushort)methodCount);
            w.Write((ushort)0);
            w.Write((ushort)fieldCount);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write((ushort)0);
            w.Write(0u);
            w.Write(MetadataLayout.TypeToken | (uint)(typeIndex + 1));
        }));

        WriteImageTypeCount(imageIndex, imageTypeCount + 1);
        return Result<ScriptTypeWrite>.Ok(new ScriptTypeWrite(typeIndex, imageIndex, fieldIndexes, methodIndexes));
    }

    public byte[] Build()
    {
        var header = new byte[MetadataLayout.HeaderSize];
        BinaryPrimitives.WriteUInt32LittleEndian(header, MetadataParser.Sanity);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), _version);

        using var body = new MemoryStream();
        int offset = header.Length;
        for (int slot = 0; slot < MetadataLayout.SlotCount; slot++)
        {
            var table = _tables[slot];
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(8 + slot * 8), offset);
            BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(12 + slot * 8), table.Count);
            body.Write(CollectionsMarshal.AsSpan(table));
            int padding = (4 - table.Count % 4) % 4;
            body.Write(new byte[padding]);
            offset += table.Count + padding;
        }

        var output = new byte[header.Length + body.Length];
        header.CopyTo(output, 0);
        body.ToArray().CopyTo(output, header.Length);
        return output;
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

    private int Count(int slot, int stride) => stride == 0 ? 0 : _tables[slot].Count / stride;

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

    private HashSet<string> ImageNames() =>
        Enumerable.Range(0, ImageCount)
            .Select(i => StringAt(BinaryPrimitives.ReadInt32LittleEndian(CollectionsMarshal.AsSpan(_tables[MetadataLayout.ImagesSlot]).Slice(i * MetadataLayout.ImageSize))))
            .ToHashSet(StringComparer.Ordinal);

    private int ReadInt32Field(int imageIndex, int fieldOffset) =>
        BinaryPrimitives.ReadInt32LittleEndian(CollectionsMarshal.AsSpan(_tables[MetadataLayout.ImagesSlot]).Slice(imageIndex * MetadataLayout.ImageSize + fieldOffset));

    private uint ReadUInt32Field(int imageIndex, int fieldOffset) =>
        BinaryPrimitives.ReadUInt32LittleEndian(CollectionsMarshal.AsSpan(_tables[MetadataLayout.ImagesSlot]).Slice(imageIndex * MetadataLayout.ImageSize + fieldOffset));

    private void WriteImageTypeCount(int imageIndex, int count) =>
        BinaryPrimitives.WriteUInt32LittleEndian(CollectionsMarshal.AsSpan(_tables[MetadataLayout.ImagesSlot]).Slice(imageIndex * MetadataLayout.ImageSize + 12), (uint)count);

    private void Append(int slot, byte[] record) => _tables[slot].AddRange(record);

    private static byte[] Record(Action<BinaryWriter> write)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream)) write(writer);
        return stream.ToArray();
    }
}
