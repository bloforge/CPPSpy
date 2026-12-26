using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class TypeTableDecodeTests
{
    private const ulong Base = 0x10000;

    private static TypeTable Table(byte[] memory, int typeCount)
    {
        var image = new BinaryImage
        {
            Path = "libil2cpp.so",
            BaseAddr = Base,
            Sections = Array.Empty<Section>(),
            Segments = [new Segment("LOAD", Base, 0, (ulong)memory.Length, (ulong)memory.Length, "RW")],
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = memory,
        };
        var metadata = new Il2CppMetadata
        {
            Version = 29,
            Data = new byte[1],
            StringOffset = 0,
            StringSize = 1,
            StringLiteralDataOffset = 0,
            DefaultDataOffset = 0,
            DefaultDataSize = 0,
            Types = Array.Empty<TypeDef>(),
            Methods = Array.Empty<MethodDef>(),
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
            Images = Array.Empty<ImageDef>(),
            Assemblies = Array.Empty<AssemblyDef>(),
            FieldDefaults = Array.Empty<FieldDefault>(),
            ParamDefaults = Array.Empty<ParamDefault>(),
            StringLiterals = Array.Empty<StringLiteralDef>(),
            FieldRefs = Array.Empty<FieldRef>(),
        };
        var registration = new Il2CppRegistration { Modules = [], Types = Base, TypesCount = typeCount };
        return new TypeTable(new PtrReader(image), registration, metadata);
    }

    private static void Put(byte[] memory, ulong address, ulong value) => BitConverter.GetBytes(value).CopyTo(memory, (int)(address - Base));

    private static void PutType(byte[] memory, ulong address, ulong data, byte code)
    {
        Put(memory, address, data);
        BitConverter.GetBytes((uint)code << 16).CopyTo(memory, (int)(address + 8 - Base));
    }

    [Fact]
    public void SelfReferencingArrayStopsInsteadOfOverflowingTheStack()
    {
        var memory = new byte[0x100];
        Put(memory, Base, Base + 0x20);
        PutType(memory, Base + 0x20, Base + 0x20, Et.SzArray);

        var type = Table(memory, 1).Get(0);

        Assert.Equal(Et.SzArray, type.Code);
        Assert.EndsWith("[]", Table(memory, 1).Name(type));
    }

    [Fact]
    public void HugeGenericArgumentCountGivesNoArguments()
    {
        var memory = new byte[0x100];
        Put(memory, Base, Base + 0x20);
        PutType(memory, Base + 0x20, Base + 0x40, Et.GenericInst);
        PutType(memory, Base + 0x60, 0, Et.Class);
        Put(memory, Base + 0x40, Base + 0x60);
        Put(memory, Base + 0x48, Base + 0x80);
        Put(memory, Base + 0x80, 0x40000000);
        Put(memory, Base + 0x88, Base + 0x90);

        var type = Table(memory, 1).Get(0);

        Assert.Equal(Et.GenericInst, type.Code);
        Assert.Empty(type.Args);
    }

    [Fact]
    public void UnmappedTypePointerDecodesAsUnknown()
    {
        var memory = new byte[0x20];
        Put(memory, Base, 0xDEAD0000);

        Assert.Equal(0, Table(memory, 1).Get(0).Code);
    }

    [Fact]
    public void GenericArgumentsAreReadFromTheInstance()
    {
        var memory = new byte[0x100];
        Put(memory, Base + 0x80, 1);
        Put(memory, Base + 0x88, Base + 0x90);
        Put(memory, Base + 0x90, Base + 0xA0);
        PutType(memory, Base + 0xA0, 0, Et.I4);

        var args = Table(memory, 0).InstArgs(Base + 0x80);

        Assert.Equal(Et.I4, Assert.Single(args).Code);
    }
}
