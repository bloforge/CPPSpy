namespace CppSpy.Core.Cli;

public static class CommandLine
{
    public const string HelpText = """
        usage:
          CppSpy.exe                                  start the app
          CppSpy.exe <file>                           start the app with a file
          CppSpy.exe dump <input> --out <folder> [options]
          CppSpy.exe --help
          CppSpy.exe --version

        dump options:
          --metadata <file>    global-metadata.dat, when the input has none
          --formats <list>     comma-separated: cs,json,header,ida,ghidra,binja,rizin,dlls,strings,report
                               default: cs,json,header,ida,ghidra,rizin,strings
          --force              replace files that already exist in the folder

        in cmd, use start /wait CppSpy.exe dump ... to wait for it to finish
        """;

    public static Result<CliRequest> Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0) return Result<CliRequest>.Ok(new CliRequest(CliMode.Gui));
        if (args[0] is "--help" or "-h" or "help") return Result<CliRequest>.Ok(new CliRequest(CliMode.Help));
        if (args[0] is "--version" or "-v") return Result<CliRequest>.Ok(new CliRequest(CliMode.Version));
        if (args[0] == "dump") return ParseDump(args.Skip(1).ToList());
        if (args.Count == 1 && !args[0].StartsWith('-')) return Result<CliRequest>.Ok(new CliRequest(CliMode.Gui));
        return Result<CliRequest>.Fail($"unknown command {args[0]}");
    }

    private static Result<CliRequest> ParseDump(IReadOnlyList<string> args)
    {
        string? input = null, metadata = null, output = null, formats = null;
        bool force = false;
        for (int i = 0; i < args.Count; i++)
        {
            string arg = args[i];
            if (arg == "--force")
            {
                force = true;
                continue;
            }
            if (arg is "--metadata" or "--out" or "--formats")
            {
                if (i + 1 >= args.Count || args[i + 1].StartsWith("--", StringComparison.Ordinal)) return Result<CliRequest>.Fail($"missing value for {arg}");
                string value = args[++i];
                switch (arg)
                {
                    case "--metadata": metadata = value; break;
                    case "--out": output = value; break;
                    default: formats = value; break;
                }
                continue;
            }
            if (arg.StartsWith('-')) return Result<CliRequest>.Fail($"unknown option {arg}");
            if (input is not null) return Result<CliRequest>.Fail($"unexpected argument {arg}");
            input = arg;
        }

        if (input is null) return Result<CliRequest>.Fail("missing input file");
        if (output is null) return Result<CliRequest>.Fail("missing --out folder");
        var chosen = formats is null ? Result<IReadOnlyList<string>>.Ok(DumpFormats.Default) : ParseFormats(formats);
        if (!chosen.IsOk) return Result<CliRequest>.Fail(chosen.Error!);
        return Result<CliRequest>.Ok(new CliRequest(CliMode.Dump, new DumpOptions(input, metadata, output, chosen.Value!, force)));
    }

    private static Result<IReadOnlyList<string>> ParseFormats(string text)
    {
        var chosen = new List<string>();
        foreach (string raw in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!DumpFormats.All.Contains(raw, StringComparer.Ordinal)) return Result<IReadOnlyList<string>>.Fail($"unknown format {raw}");
            if (!chosen.Contains(raw, StringComparer.Ordinal)) chosen.Add(raw);
        }
        if (chosen.Count == 0) return Result<IReadOnlyList<string>>.Fail("no formats given");
        return Result<IReadOnlyList<string>>.Ok(chosen);
    }
}
