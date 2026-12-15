namespace CppSpy.Core.Cli;

internal static class DumpFormats
{
    public static readonly IReadOnlyList<string> All = ["cs", "json", "header", "ida", "ghidra", "binja", "rizin", "dlls", "strings", "report", "callmap"];

    public static readonly IReadOnlyList<string> Default = ["cs", "json", "header", "ida", "ghidra", "rizin", "strings"];

    public static string FileName(string format) => format switch
    {
        "cs" => "dump.cs",
        "json" => "script.json",
        "header" => "il2cpp.h",
        "ida" => "il2cpp_names_ida.py",
        "ghidra" => "il2cpp_names_ghidra.py",
        "binja" => "il2cpp_names_binja.py",
        "rizin" => "il2cpp_names_rizin.r2",
        "dlls" => "dlls",
        "strings" => "string-literals.csv",
        "report" => "build-report.md",
        "callmap" => "call-map.json",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "unknown format"),
    };
}
