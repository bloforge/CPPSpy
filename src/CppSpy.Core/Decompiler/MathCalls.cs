namespace CppSpy.Core.Decompiler;

internal static class MathCalls
{
    internal const string Remainder = "%";

    private static readonly Dictionary<string, (string Method, int Arity)> Methods = new(StringComparer.Ordinal)
    {
        ["sin"] = ("Sin", 1),
        ["cos"] = ("Cos", 1),
        ["tan"] = ("Tan", 1),
        ["asin"] = ("Asin", 1),
        ["acos"] = ("Acos", 1),
        ["atan"] = ("Atan", 1),
        ["atan2"] = ("Atan2", 2),
        ["sinh"] = ("Sinh", 1),
        ["cosh"] = ("Cosh", 1),
        ["tanh"] = ("Tanh", 1),
        ["asinh"] = ("Asinh", 1),
        ["acosh"] = ("Acosh", 1),
        ["atanh"] = ("Atanh", 1),
        ["exp"] = ("Exp", 1),
        ["log"] = ("Log", 1),
        ["log10"] = ("Log10", 1),
        ["pow"] = ("Pow", 2),
        ["sqrt"] = ("Sqrt", 1),
        ["cbrt"] = ("Cbrt", 1),
        ["fabs"] = ("Abs", 1),
        ["floor"] = ("Floor", 1),
        ["ceil"] = ("Ceiling", 1),
        ["trunc"] = ("Truncate", 1),
        ["fmod"] = (Remainder, 2),
    };

    internal static (string Method, int Arity, bool IsDouble)? Lookup(string name)
    {
        if (Methods.TryGetValue(name, out var found)) return (found.Method, found.Arity, true);
        if (name.Length > 1 && name[^1] == 'f' && Methods.TryGetValue(name[..^1], out found)) return (found.Method, found.Arity, false);
        return null;
    }

    internal static string CSharpName(string method, bool isDouble, bool compileSafe) =>
        (compileSafe ? "System." : "") + (isDouble ? "Math" : "MathF") + "." + method;
}
