using System.Buffers.Binary;

namespace CppSpy.Core.Il2Cpp;

public static class MetadataParserV39
{
    private static int IndexWidth(int count) => count < byte.MaxValue ? 1 : count < ushort.MaxValue ? 2 : 4;

    private enum H
    {
        StringLiteral, StringLiteralData, String, Events, Properties, Methods, ParameterDefaultValues, FieldDefaultValues,
        FieldAndParameterDefaultValueData, FieldMarshaledSizes, Parameters, Fields, GenericParameters, GenericParameterConstraints,
        GenericContainers, NestedTypes, Interfaces, VtableMethods, InterfaceOffsets, TypeDefinitions, Images, Assemblies,
        FieldRefs, ReferencedAssemblies, AttributeData, AttributeDataRange, UnresolvedIndirectCallParameterTypes,
        UnresolvedIndirectCallParameterRanges, WindowsRuntimeTypeNames, WindowsRuntimeStrings, ExportedTypeDefinitions,
    }

    public static Result<Il2CppMetadata> Parse(byte[] data, int version)
    {
        const int headerTableCount = (int)H.ExportedTypeDefinitions + 1;
        const int headerSize = 8 + headerTableCount * 12;
        if (data.Length < headerSize)
            return Result<Il2CppMetadata>.Fail($"metadata header of version {version} is truncated (need {headerSize} bytes, have {data.Length})");

        (int Off, int Size, int Count) Tab(H h)
        {
            int headerOffset = 8 + 12 * (int)h;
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

        int typeDefinitionIndexSize = IndexWidth(typeDefs.Count);
        int genericContainerIndexSize = IndexWidth(genericContainers.Count);
        int parameterIndexSize = version >= 39 ? IndexWidth(parameters.Count) : 4;
        int methodIndexSize = IndexWidth(methods.Count);

        int interfaceOffsetPairSize = interfaceOffsets.Count == 0 ? 8 : interfaceOffsets.Size / interfaceOffsets.Count;
        int typeIndexSize = interfaceOffsetPairSize switch { 8 => 4, 6 => 2, 5 => 1, _ => 4 };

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

        int typeDefStructSize = 68 + 3 * typeIndexSize + genericContainerIndexSize;
        var types = Read(H.TypeDefinitions, typeDefStructSize, typeCursor =>
        {
            int name = typeCursor.I32(), namespaceIndex = typeCursor.I32();
            int byval = typeCursor.Idx(typeIndexSize), declaring = typeCursor.Idx(typeIndexSize), parent = typeCursor.Idx(typeIndexSize);
            int generic = typeCursor.Idx(genericContainerIndexSize);
            uint flags = typeCursor.U32();
            int fieldStart = typeCursor.I32(), methodStart = typeCursor.I32(), eventStart = typeCursor.I32(), propertyStart = typeCursor.I32();
            int nestedStart = typeCursor.I32(), interfacesStart = typeCursor.I32(), vtableStart = typeCursor.I32(), interfaceOffsetsStart = typeCursor.I32();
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
        var genericParams = Read(H.GenericParameters, genericParamStructSize, genericCursor =>
        {
            int owner = genericCursor.Idx(genericContainerIndexSize);
            int name = genericCursor.I32();
            short cs = genericCursor.I16(), cc = genericCursor.I16();
            ushort num = genericCursor.U16(), gpFlags = genericCursor.U16();
            return new GenericParamDef(owner, name, cs, cc, num, gpFlags);
        });

        int imageStructSize = 28 + 2 * typeDefinitionIndexSize + methodIndexSize;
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
            var assembly = new AssemblyDef(assemblyCursor.I32(), assemblyCursor.U32(), assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.U32(), assemblyCursor.I32(), assemblyCursor.U32(),
                                     assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32(), assemblyCursor.I32());
            return assembly;
        });

        var (strOff, strSize, _) = Tab(H.String);
        var (slOff, _, _) = Tab(H.StringLiteralData);
        var (ddOff, ddSize, _) = Tab(H.FieldAndParameterDefaultValueData);
        var (adOff, adSize, _) = Tab(H.AttributeData);
        var (adrOff, adrSize, _) = Tab(H.AttributeDataRange);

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
            Properties = Read(H.Properties, 20, c => new PropertyDef(c.I32(), c.I32(), c.I32(), c.U32(), c.U32())),
            Events = Read(H.Events, 24, c => new EventDef(c.I32(), c.I32(), c.I32(), c.I32(), c.I32(), c.U32())),
            GenericContainers = Read(H.GenericContainers, 16, c => new GenericContainerDef(c.I32(), c.I32(), c.I32(), c.I32())),
            GenericParams = genericParams,
            GenericConstraints = Read(H.GenericParameterConstraints, 4, c => c.I32()),
            NestedTypes = Read(H.NestedTypes, 4, c => c.I32()),
            Interfaces = Read(H.Interfaces, 4, c => c.I32()),
            VtableMethods = Read(H.VtableMethods, 4, c => c.U32()),
            InterfaceOffsets = Read(H.InterfaceOffsets, interfaceOffsetPairSize, c => new InterfaceOffsetPair(c.Idx(typeIndexSize), c.I32())),
            Images = images,
            Assemblies = assemblies,
            FieldDefaults = Read(H.FieldDefaultValues, 12, c => new FieldDefault(c.I32(), c.I32(), c.I32())),
            ParamDefaults = Read(H.ParameterDefaultValues, 12, c => new ParamDefault(c.I32(), c.I32(), c.I32())),

            StringLiterals = Read(H.StringLiteral, 4, c => new StringLiteralDef(0, c.I32())),
            FieldRefs = Read(H.FieldRefs, 8, c => new FieldRef(c.I32(), c.I32())),
        };
        return Result<Il2CppMetadata>.Ok(metadata);
    }
}
