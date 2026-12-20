namespace CppSpy.Core.Decompiler;

internal static class IndexerAccessors
{
    public static bool IsSetter(string name, int paramCount, int argCount) =>
        name == "set_Item" && paramCount == 2 && argCount == 3;
}
