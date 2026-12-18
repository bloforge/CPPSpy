using System.Buffers.Binary;
using System.Text;

namespace CppSpy.Core.Il2Cpp;

public readonly record struct TypeDef(
    int NameIndex, int NamespaceIndex, int ByvalTypeIndex, int DeclaringTypeIndex, int ParentIndex, int ElementTypeIndex,
    int GenericContainerIndex, uint Flags, int FieldStart, int MethodStart, int EventStart, int PropertyStart,
    int NestedTypesStart, int InterfacesStart, int VtableStart, int InterfaceOffsetsStart,
    ushort MethodCount, ushort PropertyCount, ushort FieldCount, ushort EventCount,
    ushort NestedTypeCount, ushort VtableCount, ushort InterfacesCount, ushort InterfaceOffsetsCount,
    uint Bitfield, uint Token)
{
    public bool IsValueType => (Bitfield & 1) != 0;
    public bool IsEnum => (Bitfield & 2) != 0;
    public bool HasFinalizer => (Bitfield & 4) != 0;
    public bool HasCctor => (Bitfield & 8) != 0;
    public bool IsBlittable => (Bitfield & 16) != 0;
}

public readonly record struct MethodDef(
    int NameIndex, int DeclaringType, int ReturnType, uint ReturnParameterToken, int ParameterStart,
    int GenericContainerIndex, uint Token, ushort Flags, ushort IFlags, ushort Slot, ushort ParameterCount);

public readonly record struct FieldDef(int NameIndex, int TypeIndex, uint Token);
public readonly record struct ParamDef(int NameIndex, uint Token, int TypeIndex);
public readonly record struct PropertyDef(int NameIndex, int Get, int Set, uint Attrs, uint Token);
public readonly record struct EventDef(int NameIndex, int TypeIndex, int Add, int Remove, int Raise, uint Token);
public readonly record struct GenericContainerDef(int OwnerIndex, int TypeArgc, int IsMethod, int GenericParameterStart);
public readonly record struct GenericParamDef(int OwnerIndex, int NameIndex, short ConstraintsStart, short ConstraintsCount, ushort Num, ushort Flags);
public readonly record struct InterfaceOffsetPair(int TypeIndex, int Offset);
public readonly record struct ImageDef(
    int NameIndex, int AssemblyIndex, int TypeStart, uint TypeCount, int ExportedTypeStart, uint ExportedTypeCount,
    int EntryPointIndex, uint Token, int CustomAttributeStart, uint CustomAttributeCount);
public readonly record struct AssemblyDef(
    int ImageIndex, uint Token, int ReferencedAssemblyStart, int ReferencedAssemblyCount, int NameIndex, int CultureIndex,
    int PublicKeyIndex, uint HashAlg, int HashLen, uint HashFlags, int Major, int Minor, int Build, int Revision);
public readonly record struct FieldDefault(int FieldIndex, int TypeIndex, int DataIndex);
public readonly record struct ParamDefault(int ParameterIndex, int TypeIndex, int DataIndex);
public readonly record struct StringLiteralDef(uint Length, int DataIndex);
public readonly record struct FieldRef(int TypeIndex, int FieldIndex);
public readonly record struct MethodSpecDef(int MethodDefIndex, int ClassInstIndex, int MethodInstIndex);
public readonly record struct GenericMethodEntry(int SpecIndex, int PointerIndex, int InvokerIndex);
public readonly record struct MetadataUsagePair(uint DestinationIndex, uint EncodedSourceIndex);

public sealed class Il2CppMetadata
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, string> _strings = new();

    public required int Version { get; init; }
    public required byte[] Data { get; init; }
    public required int StringOffset { get; init; }
    public required int StringSize { get; init; }
    public required int StringLiteralDataOffset { get; init; }
    public required int DefaultDataOffset { get; init; }
    public required int DefaultDataSize { get; init; }
    public int AttributeDataOffset { get; init; }
    public int AttributeDataSize { get; init; }
    public int AttributeDataRangeOffset { get; init; }
    public int AttributeDataRangeSize { get; init; }

    public required TypeDef[] Types { get; init; }
    public required MethodDef[] Methods { get; init; }
    public required FieldDef[] Fields { get; init; }
    public required ParamDef[] Parameters { get; init; }
    public required PropertyDef[] Properties { get; init; }
    public required EventDef[] Events { get; init; }
    public required GenericContainerDef[] GenericContainers { get; init; }
    public required GenericParamDef[] GenericParams { get; init; }
    public required int[] GenericConstraints { get; init; }
    public required int[] NestedTypes { get; init; }
    public required int[] Interfaces { get; init; }
    public required uint[] VtableMethods { get; init; }
    public required InterfaceOffsetPair[] InterfaceOffsets { get; init; }
    public required ImageDef[] Images { get; init; }
    public required AssemblyDef[] Assemblies { get; init; }
    public required FieldDefault[] FieldDefaults { get; init; }
    public required ParamDefault[] ParamDefaults { get; init; }
    public required StringLiteralDef[] StringLiterals { get; init; }
    public required FieldRef[] FieldRefs { get; init; }
    public MetadataUsagePair[] UsagePairs { get; init; } = Array.Empty<MetadataUsagePair>();
    public MethodSpecDef[]? MethodSpecs { get; init; }
    public GenericMethodEntry[]? GenericMethodTable { get; init; }

    public MetadataRecoveryReport? Recovery { get; set; }

    public List<string> Warnings { get; } = new();

    public string GetString(int index)
    {
        if (index < 0 || index >= StringSize) return "";
        if (_strings.TryGetValue(index, out var text)) return text;
        int start = StringOffset + index, limit = (int)Math.Min((long)StringOffset + StringSize, Data.Length);
        var bytes = Data.AsSpan(start, Math.Max(0, limit - start));
        int length = bytes.IndexOf((byte)0);
        text = Encoding.UTF8.GetString(length < 0 ? bytes : bytes[..length]);
        _strings[index] = text;
        return text;
    }

    public Dictionary<int, string> LiteralOverrides { get; } = new();

    public string GetStringLiteral(int index) =>
        LiteralOverrides.TryGetValue(index, out var replaced) ? replaced : OriginalStringLiteral(index);

    public string OriginalStringLiteral(int index)
    {
        if (index < 0 || index >= StringLiterals.Length) return "";
        var literal = StringLiterals[index];
        int start = StringLiteralDataOffset + literal.DataIndex;
        if (literal.DataIndex < 0 || start < 0 || (long)start + literal.Length > Data.Length) return "";
        return Encoding.UTF8.GetString(Data, start, (int)literal.Length);
    }

    public string TypeName(int typeDefIndex) => GetString(Types[typeDefIndex].NameIndex);
    public string TypeNamespace(int typeDefIndex) => GetString(Types[typeDefIndex].NamespaceIndex);

    public ReadOnlySpan<byte> DefaultData => Data.AsSpan(DefaultDataOffset, Math.Max(0, Math.Min(DefaultDataSize, Data.Length - DefaultDataOffset)));
}

public static class MetadataParser
{
    public const uint Sanity = 0xFAB11BAF;

    private static bool UsesModernAttributeTable(int version) => version >= 29;

    public static Result<Il2CppMetadata> Parse(byte[] data)
    {
        if (data.Length < 16) return Result<Il2CppMetadata>.Fail($"file is too small to be global-metadata.dat: {data.Length} bytes");
        uint sanity = BinaryPrimitives.ReadUInt32LittleEndian(data);
        if (sanity != Sanity) return ParseXorEncrypted(data, sanity);

        int version = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(4));
        try
        {
            var parsed = ParseVersion(data, version);
            if (parsed.IsOk) ClampRanges(parsed.Value!);
            return parsed;
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or OverflowException or InvalidDataException or IndexOutOfRangeException)
        {
            return Result<Il2CppMetadata>.Fail($"corrupt global-metadata.dat (version {version}): {e.Message}");
        }
    }

    private static Result<Il2CppMetadata> ParseXorEncrypted(byte[] data, uint sanity)
    {
        var decrypted = MetadataDecryptor.Decrypt(data);
        if (!decrypted.IsOk)
            return Result<Il2CppMetadata>.Fail($"not a standard global-metadata.dat (magic 0x{sanity:X8}, expected 0xFAB11BAF); {decrypted.Error}");
        var (bytes, key) = decrypted.Value!;
        var parsed = Parse(bytes);
        if (parsed.IsOk) parsed.Value!.Warnings.Add($"metadata was xor-decrypted in memory with a {key.Length}-byte key");
        return parsed;
    }

    private static void ClampRanges(Il2CppMetadata metadata)
    {
        int badTypes = 0, badMethods = 0, badImages = 0;
        static bool Fits(int start, int count, int length) => count == 0 || (start >= 0 && (long)start + count <= length);

        var types = metadata.Types;
        for (int i = 0; i < types.Length; i++)
        {
            var type = types[i];
            var fixedType = type with
            {
                FieldCount = Fits(type.FieldStart, type.FieldCount, metadata.Fields.Length) ? type.FieldCount : (ushort)0,
                MethodCount = Fits(type.MethodStart, type.MethodCount, metadata.Methods.Length) ? type.MethodCount : (ushort)0,
                EventCount = Fits(type.EventStart, type.EventCount, metadata.Events.Length) ? type.EventCount : (ushort)0,
                PropertyCount = Fits(type.PropertyStart, type.PropertyCount, metadata.Properties.Length) ? type.PropertyCount : (ushort)0,
                NestedTypeCount = Fits(type.NestedTypesStart, type.NestedTypeCount, metadata.NestedTypes.Length) ? type.NestedTypeCount : (ushort)0,
                InterfacesCount = Fits(type.InterfacesStart, type.InterfacesCount, metadata.Interfaces.Length) ? type.InterfacesCount : (ushort)0,
                VtableCount = Fits(type.VtableStart, type.VtableCount, metadata.VtableMethods.Length) ? type.VtableCount : (ushort)0,
                InterfaceOffsetsCount = Fits(type.InterfaceOffsetsStart, type.InterfaceOffsetsCount, metadata.InterfaceOffsets.Length) ? type.InterfaceOffsetsCount : (ushort)0,
            };
            if (fixedType == type) continue;
            types[i] = fixedType;
            badTypes++;
        }

        var methods = metadata.Methods;
        for (int i = 0; i < methods.Length; i++)
        {
            var method = methods[i];
            bool parametersFit = Fits(method.ParameterStart, method.ParameterCount, metadata.Parameters.Length);
            bool declaringFits = method.DeclaringType >= 0 && method.DeclaringType < types.Length;
            if (parametersFit && declaringFits) continue;
            methods[i] = method with { ParameterCount = parametersFit ? method.ParameterCount : (ushort)0, DeclaringType = declaringFits ? method.DeclaringType : 0 };
            badMethods++;
        }

        var images = metadata.Images;
        for (int i = 0; i < images.Length; i++)
        {
            var image = images[i];
            if (image.TypeCount <= int.MaxValue && Fits(image.TypeStart, (int)image.TypeCount, types.Length)) continue;
            images[i] = image with { TypeCount = 0 };
            badImages++;
        }

        if (badTypes > 0) metadata.Warnings.Add($"{badTypes:N0} types had member ranges outside their tables; those members are hidden");
        if (badMethods > 0) metadata.Warnings.Add($"{badMethods:N0} methods had a bad declaring type or parameter range");
        if (badImages > 0) metadata.Warnings.Add($"{badImages:N0} assemblies had a type range outside the type table");
    }

    private static Result<Il2CppMetadata> ParseVersion(byte[] data, int version) => version switch
    {
        >= 24 and <= 26 => ParseTables(data, version, legacy: true),
        >= 27 and <= 37 => ParseTables(data, version, legacy: false),
        38 or 39 or (>= 104 and <= 108) => MetadataParserV39.Parse(data, version),
        _ => Result<Il2CppMetadata>.Fail($"unsupported metadata version {version}"),
    };

    private enum H
    {
        StringLiteral, StringLiteralData, String, Events, Properties, Methods, ParameterDefaultValues, FieldDefaultValues,
        FieldAndParameterDefaultValueData, FieldMarshaledSizes, Parameters, Fields, GenericParameters, GenericParameterConstraints,
        GenericContainers, NestedTypes, Interfaces, VtableMethods, InterfaceOffsets, TypeDefinitions, Images, Assemblies,
        FieldRefs, ReferencedAssemblies, AttributeData, AttributeDataRange, UnresolvedIndirectCallParameterTypes,
        UnresolvedIndirectCallParameterRanges, WindowsRuntimeTypeNames, WindowsRuntimeStrings, ExportedTypeDefinitions,
        MetadataUsagePairs,
    }

    private const int LegacyTableCount = 32;

    private static int LegacySlot(H h) => h switch
    {
        < H.FieldRefs => (int)h,
        H.MetadataUsagePairs => 23,
        H.WindowsRuntimeStrings => throw new InvalidDataException("version 24 metadata has no windows runtime string table"),
        H.ExportedTypeDefinitions => 31,
        _ => (int)h + 2,
    };

    private static Result<Il2CppMetadata> ParseTables(byte[] data, int version, bool legacy)
    {
        int firstOffset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8));
        int pairs = (firstOffset - 8) / 8;
        if (legacy && pairs > LegacyTableCount)
            return Result<Il2CppMetadata>.Fail(
                $"metadata version {version} with a {pairs}-table header comes from Unity 2018 or early 2019 (metadata 24.0 or 24.1), which keeps method pointers in one global table; metadata 24.2 and later are supported");
        if (legacy && pairs < LegacyTableCount)
            return Result<Il2CppMetadata>.Fail($"metadata header of version {version} has {pairs} tables; expected {LegacyTableCount}");
        if (!legacy && pairs < (int)H.ExportedTypeDefinitions + 1)
            return Result<Il2CppMetadata>.Fail($"metadata header of version {version} has {pairs} tables; expected at least 31");

        (int Off, int Size) Tab(H h)
        {
            int headerOffset = 8 + 8 * (legacy ? LegacySlot(h) : (int)h);
            int offset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(headerOffset)), size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(headerOffset + 4));
            if (offset < 0 || size < 0 || (long)offset + size > data.Length)
                throw new InvalidDataException($"table {h} (offset {offset}, size {size}) lies outside the file");
            return (offset, size);
        }

        int methodSize = version >= 31 ? 36 : 32;

        T[] Read<T>(H h, int structSize, Func<MetaCursor, T> read)
        {
            var (off, size) = Tab(h);
            if (size % structSize != 0)
                throw new InvalidDataException($"table {h}: size {size} is not a multiple of the struct size {structSize} (metadata version {version} layout differs from the one assumed)");
            var result = new T[size / structSize];
            var cursor = new MetaCursor(data, off);
            for (int i = 0; i < result.Length; i++) { cursor.Pos = off + i * structSize; result[i] = read(cursor); }
            return result;
        }

        bool hasElementType = version < 35;
        var types = Read(H.TypeDefinitions, legacy ? 92 : hasElementType ? 88 : 84, typeCursor =>
        {
            int name = typeCursor.I32(), namespaceIndex = typeCursor.I32(), byval = typeCursor.I32();
            if (legacy) typeCursor.I32();
            return new TypeDef(
                name, namespaceIndex, byval, typeCursor.I32(), typeCursor.I32(), hasElementType ? typeCursor.I32() : -1, typeCursor.I32(), typeCursor.U32(),
                typeCursor.I32(), typeCursor.I32(), typeCursor.I32(), typeCursor.I32(), typeCursor.I32(), typeCursor.I32(), typeCursor.I32(), typeCursor.I32(),
                typeCursor.U16(), typeCursor.U16(), typeCursor.U16(), typeCursor.U16(), typeCursor.U16(), typeCursor.U16(), typeCursor.U16(), typeCursor.U16(),
                typeCursor.U32(), typeCursor.U32());
        });

        int imageCount = Tab(H.Images).Size / 40;
        int assembliesSize = Tab(H.Assemblies).Size;
        bool hashValueIndex = legacy && assembliesSize % 68 == 0 && (assembliesSize % 64 != 0 || assembliesSize / 68 == imageCount);

        var methods = Read(H.Methods, methodSize, methodCursor =>
        {
            int name = methodCursor.I32(), decl = methodCursor.I32(), ret = methodCursor.I32();
            uint retTok = version >= 31 ? methodCursor.U32() : 0;
            int parameterStart = methodCursor.I32(), genericContainer = methodCursor.I32();
            uint token = methodCursor.U32();
            return new MethodDef(name, decl, ret, retTok, parameterStart, genericContainer, token, methodCursor.U16(), methodCursor.U16(), methodCursor.U16(), methodCursor.U16());
        });

        var (strOff, strSize) = Tab(H.String);
        var (slOff, slSize) = Tab(H.StringLiteralData);
        var (ddOff, ddSize) = Tab(H.FieldAndParameterDefaultValueData);

        bool modernAttrs = UsesModernAttributeTable(version);
        var (adOff, adSize) = modernAttrs ? Tab(H.AttributeData) : (0, 0);
        var (adrOff, adrSize) = modernAttrs ? Tab(H.AttributeDataRange) : (0, 0);

        var metadata = new Il2CppMetadata
        {
            Version = version,
            Data = data,
            StringOffset = strOff,
            StringSize = strSize,
            StringLiteralDataOffset = slOff,
            DefaultDataOffset = ddOff,
            DefaultDataSize = ddSize,
            AttributeDataOffset = modernAttrs ? adOff : 0,
            AttributeDataSize = modernAttrs ? adSize : 0,
            AttributeDataRangeOffset = modernAttrs ? adrOff : 0,
            AttributeDataRangeSize = modernAttrs ? adrSize : 0,
            Types = types,
            Methods = methods,
            Fields = Read(H.Fields, 12, c => new FieldDef(c.I32(), c.I32(), c.U32())),
            Parameters = Read(H.Parameters, 12, c => new ParamDef(c.I32(), c.U32(), c.I32())),
            Properties = Read(H.Properties, 20, c => new PropertyDef(c.I32(), c.I32(), c.I32(), c.U32(), c.U32())),
            Events = Read(H.Events, 24, c => new EventDef(c.I32(), c.I32(), c.I32(), c.I32(), c.I32(), c.U32())),
            GenericContainers = Read(H.GenericContainers, 16, c => new GenericContainerDef(c.I32(), c.I32(), c.I32(), c.I32())),
            GenericParams = Read(H.GenericParameters, 16, c => new GenericParamDef(c.I32(), c.I32(), c.I16(), c.I16(), c.U16(), c.U16())),
            GenericConstraints = Read(H.GenericParameterConstraints, 4, c => c.I32()),
            NestedTypes = Read(H.NestedTypes, 4, c => c.I32()),
            Interfaces = Read(H.Interfaces, 4, c => c.I32()),
            VtableMethods = Read(H.VtableMethods, 4, c => c.U32()),
            InterfaceOffsets = Read(H.InterfaceOffsets, 8, c => new InterfaceOffsetPair(c.I32(), c.I32())),
            Images = Read(H.Images, 40, c => new ImageDef(c.I32(), c.I32(), c.I32(), c.U32(), c.I32(), c.U32(), c.I32(), c.U32(), c.I32(), c.U32())),
            Assemblies = Read(H.Assemblies, hashValueIndex ? 68 : 64, assemblyCursor =>
            {
                int image = assemblyCursor.I32();
                uint token = assemblyCursor.U32();
                int referencedStart = assemblyCursor.I32(), referencedCount = assemblyCursor.I32(), name = assemblyCursor.I32(), culture = assemblyCursor.I32();
                if (hashValueIndex) assemblyCursor.I32();
                return new AssemblyDef(image, token, referencedStart, referencedCount, name, culture, assemblyCursor.I32(), assemblyCursor.U32(), assemblyCursor.I32(), assemblyCursor.U32(),
                                       assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32());
            }),
            FieldDefaults = Read(H.FieldDefaultValues, 12, c => new FieldDefault(c.I32(), c.I32(), c.I32())),
            ParamDefaults = Read(H.ParameterDefaultValues, 12, c => new ParamDefault(c.I32(), c.I32(), c.I32())),
            StringLiterals = version >= 35
                ? StringLiteralLengths.WithLengths(Read(H.StringLiteral, 4, c => c.I32()), slSize)
                : Read(H.StringLiteral, 8, c => new StringLiteralDef(c.U32(), c.I32())),
            FieldRefs = Read(H.FieldRefs, 8, c => new FieldRef(c.I32(), c.I32())),
            UsagePairs = legacy ? Read(H.MetadataUsagePairs, 8, c => new MetadataUsagePair(c.U32(), c.U32())) : Array.Empty<MetadataUsagePair>(),
        };
        if (legacy || version == 28) metadata.Warnings.Add($"metadata version {version} is supported but has not been tested against a real build; check anything that looks wrong");
        return Result<Il2CppMetadata>.Ok(metadata);
    }
}

internal sealed class MetaCursor
{
    private readonly byte[] _d;
    public int Pos;

    public MetaCursor(byte[] data, int pos) { _d = data; Pos = pos; }

    public int I32() { int number = BinaryPrimitives.ReadInt32LittleEndian(_d.AsSpan(Pos)); Pos += 4; return number; }
    public uint U32() { uint number = BinaryPrimitives.ReadUInt32LittleEndian(_d.AsSpan(Pos)); Pos += 4; return number; }
    public short I16() { short number = BinaryPrimitives.ReadInt16LittleEndian(_d.AsSpan(Pos)); Pos += 2; return number; }
    public ushort U16() { ushort number = BinaryPrimitives.ReadUInt16LittleEndian(_d.AsSpan(Pos)); Pos += 2; return number; }
    public ulong U64() { ulong number = BinaryPrimitives.ReadUInt64LittleEndian(_d.AsSpan(Pos)); Pos += 8; return number; }
    public byte U8() => _d[Pos++];

    public int Idx(int width)
    {
        switch (width)
        {
            case 1: { byte number = U8(); return number == byte.MaxValue ? -1 : number; }
            case 2: { ushort number = U16(); return number == ushort.MaxValue ? -1 : number; }
            default: return I32();
        }
    }
}
