namespace CppSpy.Core.Cli;

internal static class DumpFormats
{
    public static readonly IReadOnlyList<string> All = ["cs", "header", "dlls", "strings"];

    public static readonly IReadOnlyList<string> Default = ["cs", "header", "strings"];

    public static string FileName(string format) => format switch
    {
        "cs" => "dump.cs",
        "header" => "il2cpp.h",
        "dlls" => "dlls",
        "strings" => "string-literals.csv",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "unknown format"),
    };
}
