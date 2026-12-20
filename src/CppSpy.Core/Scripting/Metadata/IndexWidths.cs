namespace CppSpy.Core.Scripting.Metadata;

internal readonly record struct IndexWidths(int Type, int TypeDef, int GenericContainer, int Parameter, int Interface, int Event, int Property, int NestedType, int Method, int Field)
{
    public static readonly IndexWidths Fixed = new(4, 4, 4, 4, 4, 4, 4, 4, 4, 4);

    public static int Of(int count) => count <= byte.MaxValue ? 1 : count <= ushort.MaxValue ? 2 : 4;
}
