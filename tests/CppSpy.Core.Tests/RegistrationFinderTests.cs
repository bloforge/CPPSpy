using System.Buffers.Binary;
using System.Text;
using CppSpy.Core;
using CppSpy.Core.Il2Cpp;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class RegistrationFinderTests
{
    [Theory]
    [InlineData(12, 0x1380UL, 0x1390UL)]
    [InlineData(16, 0x1378UL, 0x1390UL)]
    public void ResolvesGenericAndInvokerArraysFromTheMetadataTable(
        int stride,
        ulong genericPair,
        ulong invokerPair)
    {
        var image = CreateImage(stride, genericPair, invokerPair, out var metadata);
        var result = RegistrationFinder.Find(image, metadata);

        Assert.True(result.IsOk, result.Error);
        var registration = result.Unwrap();
        Assert.Equal(stride, registration.GenericMethodTableStride);
        Assert.Equal(0x1600UL, registration.GenericMethodPointers);
        Assert.Equal(2L, registration.GenericMethodPointersCount);
        Assert.Equal(0x1620UL, registration.InvokerPointers);
        Assert.Equal(3L, registration.InvokerPointersCount);
    }

    private static BinaryImage CreateImage(int stride, ulong genericPair, ulong invokerPair, out Il2CppMetadata metadata)
    {
        byte[] raw = new byte[0x2000];

        void U64(ulong address, ulong value) =>
            BinaryPrimitives.WriteUInt64LittleEndian(raw.AsSpan(checked((int)(address - 0x1000))), value);
        void I32(ulong address, int value) =>
            BinaryPrimitives.WriteInt32LittleEndian(raw.AsSpan(checked((int)(address - 0x1000))), value);
        void U32(ulong address, uint value) =>
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(checked((int)(address - 0x1000))), value);
        void CString(ulong address, string value)
        {
            var bytes = Encoding.UTF8.GetBytes(value + "\0");
            bytes.CopyTo(raw.AsSpan(checked((int)(address - 0x1000))));
        }

        const ulong metadataRegistration = 0x1100;
        U64(metadataRegistration + 16, 0);
        U64(metadataRegistration + 24, 0);
        U64(metadataRegistration + 32, 2);
        U64(metadataRegistration + 40, 0x1700);
        U64(metadataRegistration + 48, 1);
        U64(metadataRegistration + 56, 0x1200);
        U64(metadataRegistration + 64, 2);
        U64(metadataRegistration + 72, 0x1800);
        U64(metadataRegistration + 80, 1);
        U64(metadataRegistration + 88, 0x1900);
        U64(metadataRegistration + 96, 1);
        U64(metadataRegistration + 104, 0x1A00);
        U64(0x1200, 0x1300);

        U64(0x1400, 1);
        U64(0x1408, 0x1410);
        U64(0x1410, 0x1420);
        U64(0x1420, 0x1500);
        U32(0x1428, 1);
        U64(0x1430, 0x1520);
        CString(0x1500, "Assembly-CSharp.dll");
        U64(0x1520, 0x3000);

        U64(genericPair, 2);
        U64(genericPair + 8, 0x1600);
        if (stride == 16) U64(genericPair + 16, 0x1A20);
        U64(invokerPair, 3);
        U64(invokerPair + 8, 0x1620);
        U64(0x1600, 0x3000);
        U64(0x1608, 0x3004);
        U64(0x1620, 0x3010);
        U64(0x1628, 0x3014);
        U64(0x1630, 0x3018);

        I32(0x1700, 0);
        I32(0x1704, 1);
        I32(0x1708, 0);
        if (stride == 12)
        {
            I32(0x170C, 1);
            I32(0x1710, 0);
            I32(0x1714, -1);
        }
        else
        {
            I32(0x170C, 3);
            I32(0x1710, 1);
            I32(0x1714, 0);
            I32(0x1718, 2);
            I32(0x171C, -1);
        }

        I32(0x1800, 0);
        I32(0x1804, -1);
        I32(0x1808, -1);
        I32(0x180C, 0);
        I32(0x1810, -1);
        I32(0x1814, -1);

        metadata = new Il2CppMetadata
        {
            Version = 29,
            Data = Encoding.UTF8.GetBytes("Assembly-CSharp.dll\0"),
            StringOffset = 0,
            StringSize = Encoding.UTF8.GetByteCount("Assembly-CSharp.dll\0"),
            StringLiteralDataOffset = 0,
            DefaultDataOffset = 0,
            DefaultDataSize = 0,
            Types = [default],
            Methods = [new MethodDef(0, 0, 0, 0, 0, -1, 0, 0, 0, 0, 0)],
            Fields = Array.Empty<FieldDef>(),
            Parameters = Array.Empty<ParamDef>(),
            Properties = Array.Empty<PropertyDef>(),
            Events = Array.Empty<EventDef>(),
            GenericContainers = Array.Empty<GenericContainerDef>(),
            GenericParams = Array.Empty<GenericParamDef>(),
            GenericConstraints = Array.Empty<int>(),
            NestedTypes = Array.Empty<int>(),
            Interfaces = Array.Empty<int>(),
            VtableMethods = Array.Empty<uint>(),
            InterfaceOffsets = Array.Empty<InterfaceOffsetPair>(),
            Images = [new ImageDef(0, 0, 0, 1, 0, 0, -1, 0, 0, 0)],
            Assemblies = Array.Empty<AssemblyDef>(),
            FieldDefaults = Array.Empty<FieldDefault>(),
            ParamDefaults = Array.Empty<ParamDefault>(),
            StringLiterals = Array.Empty<StringLiteralDef>(),
            FieldRefs = Array.Empty<FieldRef>()
        };

        return new BinaryImage
        {
            Path = "registration-fixture.so",
            BaseAddr = 0x1000,
            Sections =
            [
                new Section(".data", 0x1000, 0, 0x1000, "PROGBITS", "WA"),
                new Section(".text", 0x3000, 0x1000, 0x1000, "PROGBITS", "AX")
            ],
            Segments =
            [
                new Segment("LOAD", 0x1000, 0, 0x1000, 0x1000, "RW"),
                new Segment("LOAD", 0x3000, 0x1000, 0x1000, 0x1000, "R-X")
            ],
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw
        };
    }
}
