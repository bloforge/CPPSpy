namespace CppSpy.Core.Scripting.Metadata;

internal static class MetadataLayout
{
    public const int SlotCount = 31;
    public const int HeaderSize = 8 + SlotCount * 8;

    public const int StringSlot = 2;
    public const int MethodsSlot = 5;
    public const int ParametersSlot = 10;
    public const int FieldsSlot = 11;
    public const int NestedTypesSlot = 15;
    public const int InterfacesSlot = 16;
    public const int VtableSlot = 17;
    public const int InterfaceOffsetsSlot = 18;
    public const int TypeDefinitionsSlot = 19;
    public const int ImagesSlot = 20;
    public const int AssembliesSlot = 21;
    public const int EventsSlot = 3;
    public const int PropertiesSlot = 4;

    public const int ImageSize = 40;
    public const int AssemblySize = 64;
    public const int FieldSize = 12;
    public const int ParameterSize = 12;
    public const int EventSize = 24;
    public const int PropertySize = 20;
    public const int NestedTypeSize = 4;
    public const int InterfaceSize = 4;
    public const int VtableSize = 4;
    public const int InterfaceOffsetSize = 8;

    public const uint ImageToken = 0x23000000;
    public const uint AssemblyToken = 0x20000000;
    public const uint TypeToken = 0x02000000;
    public const uint FieldToken = 0x04000000;
    public const uint MethodToken = 0x06000000;
    public const uint ParameterToken = 0x08000000;
    public const ushort NoSlot = ushort.MaxValue;

    public static bool Supports(int version) => version is >= 27 and <= 37;

    public static int TypeDefSize(int version) => version < 35 ? 88 : 84;

    public static int MethodDefSize(int version) => version >= 31 ? 36 : 32;
}
