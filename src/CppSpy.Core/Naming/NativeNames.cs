namespace CppSpy.Core.Naming;

public static class NativeNames
{
    public const string UnnamedFunctionPrefix = "unnamed_function_";

    public static string Unnamed(ulong address) => $"{UnnamedFunctionPrefix}{address:X8}";

    public static bool IsUnnamed(string name) => name.StartsWith(UnnamedFunctionPrefix, StringComparison.Ordinal);
}
