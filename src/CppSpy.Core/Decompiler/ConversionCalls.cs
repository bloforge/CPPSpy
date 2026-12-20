namespace CppSpy.Core.Decompiler;

internal static class ConversionCalls
{
    public static bool IsStaticConversion(string name, bool isStatic, int argCount) =>
        isStatic && argCount == 1 && name is "op_Implicit" or "op_Explicit";
}
