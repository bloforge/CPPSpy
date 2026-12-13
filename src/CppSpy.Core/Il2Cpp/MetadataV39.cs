using System.Buffers.Binary;

namespace CppSpy.Core.Il2Cpp;

public static class MetadataParserV39
{
    private enum H
    {
        StringLiteral, StringLiteralData, String, Events, Properties, Methods, ParameterDefaultValues, FieldDefaultValues,
        FieldAndParameterDefaultValueData, FieldMarshaledSizes, Parameters, Fields, GenericParameters, GenericParameterConstraints,
        GenericContainers, NestedTypes, Interfaces, VtableMethods, InterfaceOffsets, TypeDefinitions, Images, Assemblies,
        FieldRefs, ReferencedAssemblies, AttributeData, AttributeDataRange, UnresolvedIndirectCallParameterTypes,
        UnresolvedIndirectCallParameterRanges, WindowsRuntimeTypeNames, WindowsRuntimeStrings, ExportedTypeDefinitions,
        MethodSpecsOnGenericType, GenericMethodSpecsOnType, MethodSpecs, GenericMethodFunctions, GenericMethodFunctionsWithAdjustor,
        InvokerIndices,
    }

    internal static int IndexWidth(int count) => count <= byte.MaxValue ? 1 : count <= ushort.MaxValue ? 2 : 4;

    public static Result<Il2CppMetadata> Parse(byte[] data, int version)
    {
        int slotCount = (int)H.ExportedTypeDefinitions + 1 + (version >= 104 ? 1 : 0) + (version >= 108 ? 9 : 0);
        int headerSize = 8 + slotCount * 12;
        if (data.Length < headerSize)
            return Result<Il2CppMetadata>.Fail($"metadata header of version {version} is truncated (need {headerSize} bytes, have {data.Length})");

        int Slot(H h) => version >= 104 && h > H.TypeDefinitions ? (int)h + 1 : (int)h;

        (int Off, int Size, int Count) Tab(H h)
        {
            int headerOffset = 8 + 12 * Slot(h);
            int offset = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(headerOffset));
            int size = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(headerOffset + 4));
            int count = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(headerOffset + 8));
            if (offset < 0 || size < 0 || (long)offset + size > data.Length)
                throw new InvalidDataException($"table {h} (offset {offset}, size {size}) lies outside the file");
            return (offset, size, count);
        }

        var typeDefs = Tab(H.TypeDefinitions);
        var genericContainers = Tab(H.GenericContainers);
        var parameters = Tab(H.Parameters);
        var interfaceOffsets = Tab(H.InterfaceOffsets);
        var methods = Tab(H.Methods);
        var events = Tab(H.Events);
        var properties = Tab(H.Properties);
        var nestedTypes = Tab(H.NestedTypes);
        var genericParams = Tab(H.GenericParameters);
        var fieldTable = Tab(H.Fields);
        var defaultData = Tab(H.FieldAndParameterDefaultValueData);

        int interfaceOffsetPairSize = interfaceOffsets.Count == 0 ? 8 : interfaceOffsets.Size / interfaceOffsets.Count;
        int typeIndexSize = interfaceOffsetPairSize - sizeof(int);
        if (typeIndexSize is not (1 or 2 or 4))
            return Result<Il2CppMetadata>.Fail($"metadata version {version} has an interface offset pair of {interfaceOffsetPairSize} bytes, which is not a supported type index width");

        int typeDefinitionIndexSize = IndexWidth(typeDefs.Count);
        int genericContainerIndexSize = IndexWidth(genericContainers.Count);
        int parameterIndexSize = version >= 39 ? IndexWidth(parameters.Count) : 4;
        int interfaceIndexSize = version >= 104 ? IndexWidth(interfaceOffsets.Count) : 4;
        int eventIndexSize = version >= 104 ? IndexWidth(events.Count) : 4;
        int propertyIndexSize = version >= 104 ? IndexWidth(properties.Count) : 4;
        int nestedTypeIndexSize = version >= 104 ? IndexWidth(nestedTypes.Count) : 4;
        int nestedTypeEntrySize = nestedTypes.Count > 0 ? nestedTypes.Size / nestedTypes.Count : 4;
        if (nestedTypeEntrySize is not (1 or 2 or 4))
            return Result<Il2CppMetadata>.Fail($"metadata version {version} has nested type entries of {nestedTypeEntrySize} bytes, which is not a supported width");
        int methodIndexSize = version >= 105 ? IndexWidth(methods.Count) : 4;
        int genericParameterIndexSize = version >= 106 ? IndexWidth(genericParams.Count) : 4;
        int fieldIndexSize = version >= 106 ? IndexWidth(fieldTable.Count) : 4;
        int defaultValueIndexSize = version >= 106 ? IndexWidth(defaultData.Count) : 4;

        T[] Read<T>(H h, int structSize, Func<MetaCursor, T> read)
        {
            var (off, size, _) = Tab(h);
            if (size % structSize != 0)
                throw new InvalidDataException(
                    $"table {h}: size {size} is not a multiple of the computed struct size {structSize} " +
                    $"(metadata version {version}'s packed layout differs from the one assumed here)");
            var result = new T[size / structSize];
            var cursor = new MetaCursor(data, off);
            for (int i = 0; i < result.Length; i++) { cursor.Pos = off + i * structSize; result[i] = read(cursor); }
            return result;
        }

        int typeDefStructSize = 8 + 3 * typeIndexSize + genericContainerIndexSize + 4 + fieldIndexSize + methodIndexSize
            + eventIndexSize + propertyIndexSize + nestedTypeIndexSize + interfaceIndexSize + 4 + interfaceIndexSize + 16 + 8;
        var types = Read(H.TypeDefinitions, typeDefStructSize, typeCursor =>
        {
            int name = typeCursor.I32(), namespaceIndex = typeCursor.I32();
            int byval = typeCursor.Idx(typeIndexSize), declaring = typeCursor.Idx(typeIndexSize), parent = typeCursor.Idx(typeIndexSize);
            int generic = typeCursor.Idx(genericContainerIndexSize);
            uint flags = typeCursor.U32();
            int fieldStart = typeCursor.Idx(fieldIndexSize), methodStart = typeCursor.Idx(methodIndexSize);
            int eventStart = typeCursor.Idx(eventIndexSize), propertyStart = typeCursor.Idx(propertyIndexSize);
            int nestedStart = typeCursor.Idx(nestedTypeIndexSize), interfacesStart = typeCursor.Idx(interfaceIndexSize);
            int vtableStart = typeCursor.I32();
            int interfaceOffsetsStart = typeCursor.Idx(interfaceIndexSize);
            ushort mc = typeCursor.U16(), pc = typeCursor.U16(), fc = typeCursor.U16(), ec = typeCursor.U16(), ntc = typeCursor.U16(), vc = typeCursor.U16(), ic = typeCursor.U16(), ioc = typeCursor.U16();
            uint bitfield = typeCursor.U32(), token = typeCursor.U32();
            return new TypeDef(name, namespaceIndex, byval, declaring, parent, ElementTypeIndex: -1, generic, flags,
                fieldStart, methodStart, eventStart, propertyStart, nestedStart, interfacesStart, vtableStart, interfaceOffsetsStart,
                mc, pc, fc, ec, ntc, vc, ic, ioc, bitfield, token);
        });

        int methodStructSize = 20 + typeDefinitionIndexSize + typeIndexSize + parameterIndexSize + genericContainerIndexSize;
        var methodDefs = Read(H.Methods, methodStructSize, methodCursor =>
        {
            int name = methodCursor.I32();
            int declaringType = methodCursor.Idx(typeDefinitionIndexSize);
            int returnType = methodCursor.Idx(typeIndexSize);
            uint returnParamToken = methodCursor.U32();
            int paramStart = methodCursor.Idx(parameterIndexSize);
            int generic = methodCursor.Idx(genericContainerIndexSize);
            uint token = methodCursor.U32();
            return new MethodDef(name, declaringType, returnType, returnParamToken, paramStart, generic, token,
                methodCursor.U16(), methodCursor.U16(), methodCursor.U16(), methodCursor.U16());
        });

        int fieldStructSize = 8 + typeIndexSize;
        var fields = Read(H.Fields, fieldStructSize, c => new FieldDef(c.I32(), c.Idx(typeIndexSize), c.U32()));

        int paramStructSize = 8 + typeIndexSize;
        var paramsArr = Read(H.Parameters, paramStructSize, parameterCursor =>
        {
            int name = parameterCursor.I32(); uint token = parameterCursor.U32(); int typeIdx = parameterCursor.Idx(typeIndexSize);
            return new ParamDef(name, token, typeIdx);
        });

        int genericParamStructSize = 12 + genericContainerIndexSize;
        var genericParamRecords = Read(H.GenericParameters, genericParamStructSize, genericCursor =>
        {
            int owner = genericCursor.Idx(genericContainerIndexSize);
            int name = genericCursor.I32();
            short cs = genericCursor.I16(), cc = genericCursor.I16();
            ushort num = genericCursor.U16(), gpFlags = genericCursor.U16();
            return new GenericParamDef(owner, name, cs, cc, num, gpFlags);
        });

        int imageStructSize = 28 + 2 * typeDefinitionIndexSize + methodIndexSize + (version >= 108 ? 16 + typeDefinitionIndexSize : 0);
        var images = Read(H.Images, imageStructSize, imageCursor =>
        {
            int name = imageCursor.I32();
            int assemblyIndex = imageCursor.I32();
            int typeStart = imageCursor.Idx(typeDefinitionIndexSize);
            uint typeCount = imageCursor.U32();
            int exportedTypeStart = imageCursor.Idx(typeDefinitionIndexSize);
            uint exportedTypeCount = imageCursor.U32();
            int entryPoint = imageCursor.Idx(methodIndexSize);
            uint token = imageCursor.U32();
            int caStart = imageCursor.I32(); uint caCount = imageCursor.U32();
            return new ImageDef(name, assemblyIndex, typeStart, typeCount, exportedTypeStart, exportedTypeCount, entryPoint, token, caStart, caCount);
        });

        const int assemblyStructSize = 68;
        var assemblies = Read(H.Assemblies, assemblyStructSize, assemblyCursor =>
        {
            int image = assemblyCursor.I32();
            uint token = assemblyCursor.U32();
            assemblyCursor.U32();
            return new AssemblyDef(image, token, assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.U32(), assemblyCursor.I32(), assemblyCursor.U32(),
                                   assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32());
        });

        var (strOff, strSize, _) = Tab(H.String);
        var (slOff, slSize, _) = Tab(H.StringLiteralData);
        var (ddOff, ddSize, _) = Tab(H.FieldAndParameterDefaultValueData);
        var (adOff, adSize, _) = Tab(H.AttributeData);
        var (adrOff, adrSize, _) = Tab(H.AttributeDataRange);

        (MethodSpecDef[]?, GenericMethodEntry[]?) GenericTables()
        {
            var onType = Tab(H.MethodSpecsOnGenericType);
            var onMethod = Tab(H.GenericMethodSpecsOnType);
            var full = Tab(H.MethodSpecs);
            var plain = Tab(H.GenericMethodFunctions);
            var adjustor = Tab(H.GenericMethodFunctionsWithAdjustor);
            var invokers = Tab(H.InvokerIndices);

            int instIndexSize = onType.Count > 0 ? onType.Size / onType.Count - methodIndexSize
                : onMethod.Count > 0 ? onMethod.Size / onMethod.Count - methodIndexSize
                : full.Count > 0 ? (full.Size / full.Count - methodIndexSize) / 2 : 4;
            int specIndexSize = IndexWidth(onType.Count + onMethod.Count + full.Count);
            int invokerIndexSize = invokers.Count > 0 ? invokers.Size / invokers.Count : 4;
            int pointerIndexSize = plain.Count > 0 ? plain.Size / plain.Count - specIndexSize - invokerIndexSize : 4;
            int adjustorIndexSize = adjustor.Count > 0 ? adjustor.Size / adjustor.Count - specIndexSize - invokerIndexSize - pointerIndexSize : 4;
            foreach (int size in new[] { instIndexSize, invokerIndexSize, pointerIndexSize, adjustorIndexSize })
                if (size is not (1 or 2 or 4))
                    throw new InvalidDataException($"metadata version {version} has a generic method index of {size} bytes, which is not a supported width");

            var specs = Read(H.MethodSpecsOnGenericType, methodIndexSize + instIndexSize, c => new MethodSpecDef(c.Idx(methodIndexSize), c.Idx(instIndexSize), -1))
                .Concat(Read(H.GenericMethodSpecsOnType, methodIndexSize + instIndexSize, c => new MethodSpecDef(c.Idx(methodIndexSize), -1, c.Idx(instIndexSize))))
                .Concat(Read(H.MethodSpecs, methodIndexSize + 2 * instIndexSize, c => new MethodSpecDef(c.Idx(methodIndexSize), c.Idx(instIndexSize), c.Idx(instIndexSize))))
                .ToArray();
            int entrySize = specIndexSize + pointerIndexSize + invokerIndexSize;
            GenericMethodEntry Entry(MetaCursor c) => new(c.Idx(specIndexSize), c.Idx(pointerIndexSize), c.Idx(invokerIndexSize));
            var table = Read(H.GenericMethodFunctions, entrySize, Entry).Concat(Read(H.GenericMethodFunctionsWithAdjustor, entrySize + adjustorIndexSize, Entry)).ToArray();
            return (specs, table);
        }

        int genericContainerStructSize = version >= 106 ? 7 + genericParameterIndexSize : 16;
        var (methodSpecs, genericMethodTable) = version >= 108 ? GenericTables() : (null, null);
        var metadata = new Il2CppMetadata
        {
            Version = version,
            Data = data,
            StringOffset = strOff,
            StringSize = strSize,
            StringLiteralDataOffset = slOff,
            DefaultDataOffset = ddOff,
            DefaultDataSize = ddSize,
            AttributeDataOffset = adOff,
            AttributeDataSize = adSize,
            AttributeDataRangeOffset = adrOff,
            AttributeDataRangeSize = adrSize,
            Types = types,
            Methods = methodDefs,
            Fields = fields,
            Parameters = paramsArr,
            Properties = Read(H.Properties, 4 + 2 * methodIndexSize + 8, c => new PropertyDef(c.I32(), c.Idx(methodIndexSize), c.Idx(methodIndexSize), c.U32(), c.U32())),
            Events = Read(H.Events, 4 + typeIndexSize + 3 * methodIndexSize + 4, c => new EventDef(c.I32(), c.Idx(typeIndexSize), c.Idx(methodIndexSize), c.Idx(methodIndexSize), c.Idx(methodIndexSize), c.U32())),
            GenericContainers = Read(H.GenericContainers, genericContainerStructSize, c => version >= 106
                ? new GenericContainerDef(c.I32(), c.U16(), c.U8(), c.Idx(genericParameterIndexSize))
                : new GenericContainerDef(c.I32(), c.I32(), c.I32(), c.Idx(genericParameterIndexSize))),
            GenericParams = genericParamRecords,
            GenericConstraints = Read(H.GenericParameterConstraints, typeIndexSize, c => c.Idx(typeIndexSize)),
            NestedTypes = Read(H.NestedTypes, nestedTypeEntrySize, c => c.Idx(nestedTypeEntrySize)),
            Interfaces = Read(H.Interfaces, typeIndexSize, c => c.Idx(typeIndexSize)),
            VtableMethods = Read(H.VtableMethods, 4, c => c.U32()),
            InterfaceOffsets = Read(H.InterfaceOffsets, interfaceOffsetPairSize, c => new InterfaceOffsetPair(c.Idx(typeIndexSize), c.I32())),
            Images = images,
            Assemblies = assemblies,
            FieldDefaults = Read(H.FieldDefaultValues, fieldIndexSize + typeIndexSize + defaultValueIndexSize, c => new FieldDefault(c.Idx(fieldIndexSize), c.Idx(typeIndexSize), c.Idx(defaultValueIndexSize))),
            ParamDefaults = Read(H.ParameterDefaultValues, parameterIndexSize + typeIndexSize + defaultValueIndexSize, c => new ParamDefault(c.Idx(parameterIndexSize), c.Idx(typeIndexSize), c.Idx(defaultValueIndexSize))),
            StringLiterals = StringLiteralLengths.WithLengths(Read(H.StringLiteral, 4, c => c.I32()), slSize),
            FieldRefs = Read(H.FieldRefs, typeIndexSize + fieldIndexSize, c => new FieldRef(c.Idx(typeIndexSize), c.Idx(fieldIndexSize))),
            MethodSpecs = methodSpecs,
            GenericMethodTable = genericMethodTable,
        };
        PointEnumsAtSystemEnum(metadata);
        if (version is >= 104 and < 108)
            metadata.Warnings.Add($"metadata version {version} is supported but has not been tested against a real build; check anything that looks wrong");
        return Result<Il2CppMetadata>.Ok(metadata);
    }

    internal static void PointEnumsAtSystemEnum(Il2CppMetadata metadata)
    {
        var types = metadata.Types;
        int systemEnum = Array.FindIndex(types, type => metadata.GetString(type.NameIndex) == "Enum" && metadata.GetString(type.NamespaceIndex) == "System");
        if (systemEnum < 0) return;
        int enumType = types[systemEnum].ByvalTypeIndex;
        for (int i = 0; i < types.Length; i++)
            if (types[i].IsEnum && types[i].ParentIndex >= 0 && types[i].ParentIndex != enumType)
                types[i] = types[i] with { ElementTypeIndex = types[i].ParentIndex, ParentIndex = enumType };
    }
}
