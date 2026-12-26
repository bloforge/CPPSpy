using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Fixes;

namespace CppSpy.Core.Cli;

public static class CommandLine
{
    public const string HelpText = """
        usage:
          CppSpy.exe                                  start the app
          CppSpy.exe <file>                           start the app with a file
          CppSpy.exe dump <input> --out <folder> [options]
          CppSpy.exe dump <folder> --out <folder> [options]
          CppSpy.exe info <input> [--metadata <file>]
          CppSpy.exe find <input> <pattern> [--metadata <file>] [--kind type|method|field|string]
          CppSpy.exe run <input> <script.csx> [--metadata <file>]
          CppSpy.exe compile-script <input> <script.cs> [--metadata <file>]
          CppSpy.exe save-apk <input.apk> --out <new.apk> [--library <file>] [--metadata <file>]
          CppSpy.exe --help
          CppSpy.exe --version

        dump options:
          --metadata <file>    global-metadata.dat, when the input has none
          --formats <list>     comma-separated: cs,header,dlls,strings
                               default: cs,header,strings
          --force              replace files that already exist in the folder

        a folder input dumps every .apk, .aab, .xapk and .so file in it, one at a time,
        into a subfolder of --out named after the file; it cannot be used with --metadata

        info prints the file, architecture, size, sha-256, function, import and export counts,
        and the il2cpp metadata version and image, type, method, field and string literal counts

        run executes a C# script against the input, with the same globals as the console
        (Image, Fn, Disasm, Pseudo, XRefsTo, FindStrings, Print), and prints what it prints;
        it exits 1 when the script does not compile or throws

        compile-script compiles a C# file against the input's il2cpp metadata, as a hook would, and prints each diagnostic as file:line:column; it exits 1 when there is an error

        find options:
          --metadata <file>    global-metadata.dat, when the input has none
          --kind <kind>        only search type, method, field or string names
        a pattern is a name with * and ? wildcards, such as get_Is*; a dot matches the full type name and member, such as *Player.Jump
        find exits 1 when nothing matches

        save-apk options:
          --out <file>         the new apk, which must not be the input
          --library <file>     replacement for lib/arm64-v8a/libil2cpp.so
          --metadata <file>    replacement for assets/bin/Data/Managed/Metadata/global-metadata.dat
        save-apk keeps every other entry, signs the new apk with the cppspy key in %APPDATA%\CPPSpy (v1, v2 and v3), and reads the signatures back before it reports success; the input is never changed

        an option value can also follow an equals sign, such as --out=folder

        in cmd, use start /wait CppSpy.exe dump ... to wait for it to finish
        """;

    public static Result<CliRequest> Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return Result<CliRequest>.Ok(new CliRequest(CliMode.Gui));
        if (args[0] is "--help" or "-h" or "help") return Result<CliRequest>.Ok(new CliRequest(CliMode.Help));
        if (args[0] is "--version" or "-v") return Result<CliRequest>.Ok(new CliRequest(CliMode.Version));
        if (args.Skip(1).Any(arg => arg is "--help" or "-h")) return Result<CliRequest>.Ok(new CliRequest(CliMode.Help));
        if (args[0] == "dump") return ParseDump(args.Skip(1).ToList());
        if (args[0] == "info") return ParseInfo(args.Skip(1).ToList());
        if (args[0] == "find") return ParseFind(args.Skip(1).ToList());
        if (args[0] == "run") return ParseRun(args.Skip(1).ToList());
        if (args[0] == "compile-script") return ParseCompileScript(args.Skip(1).ToList());
        if (args[0] == "save-apk") return ParseSaveApk(args.Skip(1).ToList());
        if (args.Count == 1 && !args[0].StartsWith('-')) return Result<CliRequest>.Ok(new CliRequest(CliMode.Gui));
        return Result<CliRequest>.Fail($"unknown command {args[0]}; {(Closest(args[0], Commands) is { } command ? $"did you mean {command}? " : "")}run CppSpy.exe --help");
    }

    private static readonly IReadOnlyList<string> Commands = ["dump", "info", "find", "run", "compile-script", "save-apk"];

    private static string? Closest(string typed, IEnumerable<string> names) =>
        names
            .Select(name => (Name: name, Score: NameDistance.Score(typed, name)))
            .Where(item => item.Score is not null)
            .OrderBy(item => item.Score)
            .Select(item => item.Name).FirstOrDefault();

    private static Result<CliRequest> ParseDump(IReadOnlyList<string> args)
    {
        var parsed = ParseInputs(args, ["--metadata", "--out", "--formats"], ["--force"]);
        if (!parsed.IsOk) return Result<CliRequest>.Fail(parsed.Error!);
        var (positional, values) = parsed.Value!;
        if (positional.Count == 0) return Result<CliRequest>.Fail("missing input file");
        if (positional.Count > 1) return Result<CliRequest>.Fail($"unexpected argument {positional[1]}");
        if (!values.TryGetValue("--out", out string? output)) return Result<CliRequest>.Fail("missing --out folder");
        var chosen = values.TryGetValue("--formats", out string? formats) ? ParseFormats(formats) : Result<IReadOnlyList<string>>.Ok(DumpFormats.Default);
        if (!chosen.IsOk) return Result<CliRequest>.Fail(chosen.Error!);
        var options = new DumpOptions(positional[0], values.GetValueOrDefault("--metadata"), output, chosen.Value!, values.ContainsKey("--force"));
        return Result<CliRequest>.Ok(new CliRequest(CliMode.Dump, options));
    }

    private static Result<CliRequest> ParseInfo(IReadOnlyList<string> args)
    {
        var parsed = ParseInputs(args, ["--metadata"]);
        if (!parsed.IsOk) return Result<CliRequest>.Fail(parsed.Error!);
        var (positional, values) = parsed.Value!;
        if (positional.Count == 0) return Result<CliRequest>.Fail("missing input file");
        if (positional.Count > 1) return Result<CliRequest>.Fail($"unexpected argument {positional[1]}");
        return Result<CliRequest>.Ok(new CliRequest(CliMode.Info, Info: new InfoOptions(positional[0], values.GetValueOrDefault("--metadata"))));
    }

    private static Result<CliRequest> ParseRun(IReadOnlyList<string> args)
    {
        var parsed = ParseInputs(args, ["--metadata"]);
        if (!parsed.IsOk) return Result<CliRequest>.Fail(parsed.Error!);
        var (positional, values) = parsed.Value!;
        if (positional.Count == 0) return Result<CliRequest>.Fail("missing input file");
        if (positional.Count == 1) return Result<CliRequest>.Fail("missing script file");
        if (positional.Count > 2) return Result<CliRequest>.Fail($"unexpected argument {positional[2]}");
        return Result<CliRequest>.Ok(new CliRequest(CliMode.RunScript, RunScript: new RunScriptOptions(positional[0], values.GetValueOrDefault("--metadata"), positional[1])));
    }

    private static Result<CliRequest> ParseCompileScript(IReadOnlyList<string> args)
    {
        var parsed = ParseInputs(args, ["--metadata"]);
        if (!parsed.IsOk) return Result<CliRequest>.Fail(parsed.Error!);
        var (positional, values) = parsed.Value!;
        if (positional.Count == 0) return Result<CliRequest>.Fail("missing input file");
        if (positional.Count == 1) return Result<CliRequest>.Fail("missing script file");
        if (positional.Count > 2) return Result<CliRequest>.Fail($"unexpected argument {positional[2]}");
        return Result<CliRequest>.Ok(new CliRequest(CliMode.CompileScript, CompileScript: new CompileScriptOptions(positional[0], values.GetValueOrDefault("--metadata"), positional[1])));
    }

    private static Result<CliRequest> ParseSaveApk(IReadOnlyList<string> args)
    {
        var parsed = ParseInputs(args, ["--out", "--library", "--metadata"]);
        if (!parsed.IsOk) return Result<CliRequest>.Fail(parsed.Error!);
        var (positional, values) = parsed.Value!;
        if (positional.Count == 0) return Result<CliRequest>.Fail("missing input file");
        if (positional.Count > 1) return Result<CliRequest>.Fail($"unexpected argument {positional[1]}");
        if (!values.TryGetValue("--out", out string? output)) return Result<CliRequest>.Fail("missing --out file");
        if (string.Equals(Path.GetFullPath(positional[0]), Path.GetFullPath(output), StringComparison.OrdinalIgnoreCase)) return Result<CliRequest>.Fail("--out must be a different file from the input");
        var options = new SaveApkOptions(positional[0], output, values.GetValueOrDefault("--library"), values.GetValueOrDefault("--metadata"));
        return Result<CliRequest>.Ok(new CliRequest(CliMode.SaveApk, SaveApk: options));
    }

    private static Result<CliRequest> ParseFind(IReadOnlyList<string> args)
    {
        var parsed = ParseInputs(args, ["--metadata", "--kind"]);
        if (!parsed.IsOk) return Result<CliRequest>.Fail(parsed.Error!);
        var (positional, values) = parsed.Value!;
        if (positional.Count == 0) return Result<CliRequest>.Fail("missing input file");
        if (positional.Count == 1) return Result<CliRequest>.Fail("missing pattern");
        if (positional.Count > 2) return Result<CliRequest>.Fail($"unexpected argument {positional[2]}");
        if (NamePattern.Parse(positional[1]) is { IsOk: false } bad) return Result<CliRequest>.Fail(bad.Error!);
        string? kind = values.GetValueOrDefault("--kind");
        if (kind is not null && !FindRunner.Kinds.Contains(kind, StringComparer.Ordinal)) return Result<CliRequest>.Fail($"unknown kind {kind}; use {string.Join(", ", FindRunner.Kinds)}");
        return Result<CliRequest>.Ok(new CliRequest(CliMode.Find, Find: new FindOptions(positional[0], values.GetValueOrDefault("--metadata"), positional[1], kind)));
    }

    private static Result<(List<string> Positional, Dictionary<string, string> Values)> ParseInputs(IReadOnlyList<string> args, IReadOnlyList<string> options, IReadOnlyList<string>? flags = null)
    {
        var positional = new List<string>();
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (flags is not null && flags.Contains(arg, StringComparer.Ordinal))
            {
                values[arg] = "";
                continue;
            }
            int equals = arg.StartsWith("--", StringComparison.Ordinal) ? arg.IndexOf('=') : -1;
            if (equals > 2 && options.Contains(arg[..equals], StringComparer.Ordinal))
            {
                string name = arg[..equals];
                if (equals == arg.Length - 1) return Result<(List<string>, Dictionary<string, string>)>.Fail($"missing value for {name}");
                if (values.ContainsKey(name)) return Result<(List<string>, Dictionary<string, string>)>.Fail($"{name} given twice");
                values[name] = arg[(equals + 1)..];
                continue;
            }
            if (options.Contains(arg, StringComparer.Ordinal))
            {
                if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal)) return Result<(List<string>, Dictionary<string, string>)>.Fail($"missing value for {arg}");
                if (values.ContainsKey(arg)) return Result<(List<string>, Dictionary<string, string>)>.Fail($"{arg} given twice");
                values[arg] = args[++i];
                continue;
            }
            if (arg.StartsWith('-')) return Result<(List<string>, Dictionary<string, string>)>.Fail($"unknown option {arg}{(Closest(arg, options.Concat(flags ?? [])) is { } near ? $"; did you mean {near}?" : "")}");
            positional.Add(arg);
        }
        return Result<(List<string>, Dictionary<string, string>)>.Ok((positional, values));
    }

    private static Result<IReadOnlyList<string>> ParseFormats(string text)
    {
        var chosen = new List<string>();
        foreach (string raw in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!DumpFormats.All.Contains(raw, StringComparer.Ordinal)) return Result<IReadOnlyList<string>>.Fail($"unknown format {raw}; use {string.Join(", ", DumpFormats.All)}");
            if (!chosen.Contains(raw, StringComparer.Ordinal)) chosen.Add(raw);
        }
        if (chosen.Count == 0) return Result<IReadOnlyList<string>>.Fail("no formats given");
        return Result<IReadOnlyList<string>>.Ok(chosen);
    }
}
