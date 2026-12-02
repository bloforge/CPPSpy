namespace CppSpy.Core.Naming;

public static class NativeNames
{
    public const string UnnamedFunctionPrefix = "unnamed_function_";

    public static string Unnamed(ulong address) => $"{UnnamedFunctionPrefix}{address:X8}";

    public static bool IsUnnamed(string name) => name.StartsWith(UnnamedFunctionPrefix, StringComparison.Ordinal);

    public static bool IsGenerated(string name) =>
        IsUnnamed(name)
        || name.StartsWith("sub_", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("FUN_", StringComparison.OrdinalIgnoreCase)
        || name.StartsWith("nullsub_", StringComparison.OrdinalIgnoreCase);

    public static string ForCSharp(ulong address, string? displayName, IEnumerable<string>? aliases = null)
    {
        if (!string.IsNullOrWhiteSpace(displayName) && !IsGenerated(displayName))
            return displayName;

        if (aliases is not null)
        {
            foreach (string alias in aliases)
                if (!string.IsNullOrWhiteSpace(alias) && !IsGenerated(alias))
                    return alias;
        }

        return $"unresolved_native_function_0x{address:X}";
    }
}
