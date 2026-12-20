namespace CppSpy.Core.Scripting.Metadata;

internal static class MetadataLayout
{
    public const int LegacySlotCount = 31;
    public const int StringSlot = 2;
    public const int EventsSlot = 3;
    public const int PropertiesSlot = 4;
    public const int MethodsSlot = 5;
    public const int ParametersSlot = 10;
    public const int FieldsSlot = 11;
    public const int GenericContainersSlot = 14;
    public const int NestedTypesSlot = 15;
    public const int InterfacesSlot = 16;
    public const int VtableSlot = 17;
    public const int InterfaceOffsetsSlot = 18;
    public const int TypeDefinitionsSlot = 19;
    public const int ImagesSlot = 20;
    public const int AssembliesSlot = 21;

    public const uint ImageToken = 0x23000000;
    public const uint AssemblyToken = 0x20000000;
    public const uint TypeToken = 0x02000000;
    public const uint FieldToken = 0x04000000;
    public const uint MethodToken = 0x06000000;
    public const uint ParameterToken = 0x08000000;
    public const ushort NoSlot = ushort.MaxValue;

    public static bool Supports(int version) => version is >= 27 and <= 39 or >= 104 and <= 108;

    public static bool Packed(int version) => version >= 38;

    public static int SlotCount(int version) => LegacySlotCount + (version >= 104 ? 1 : 0) + (version >= 108 ? 9 : 0);

    public static int EntrySize(int version) => Packed(version) ? 12 : 8;

    public static int HeaderSize(int version) => 8 + SlotCount(version) * EntrySize(version);

    public static int Slot(int version, int table) => version >= 104 && table > TypeDefinitionsSlot ? table + 1 : table;

    public static int Stride(int version, int table) => table switch
    {
        EventsSlot => 24,
        PropertiesSlot => 20,
        MethodsSlot => version >= 31 ? 36 : 32,
        ParametersSlot or FieldsSlot => 12,
        GenericContainersSlot => 16,
        NestedTypesSlot or InterfacesSlot or VtableSlot => 4,
        InterfaceOffsetsSlot => 8,
        TypeDefinitionsSlot => TypeDefSize(version),
        ImagesSlot => 40,
        AssembliesSlot => 64,
        _ => 1,
    };

    public static int TypeDefSize(int version) => version < 35 ? 88 : 84;
}
