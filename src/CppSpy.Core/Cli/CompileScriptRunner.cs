using CppSpy.Core.Scripting.Patching;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Cli;

public static class CompileScriptRunner
{
    public static async Task<int> RunAsync(CompileScriptOptions options, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        string source;
        try
        {
            source = await File.ReadAllTextAsync(options.Script, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"cannot read {PathDisplay.Mask(options.Script)}: {exception.Message}");
            return 1;
        }

        using var workspace = await DumpRunner.OpenAsync(options.Input, options.Metadata, error, error, cancellationToken);
        if (workspace is null) return 1;
        if (workspace.Il2Cpp is null)
        {
            error.WriteLine("no il2cpp metadata found; pass --metadata");
            return 1;
        }

        var compiled = ScriptCompiler.Compile(workspace.Il2Cpp, workspace.Image, source);
        if (!compiled.IsOk)
        {
            error.WriteLine(compiled.Error);
            return 1;
        }
        var script = compiled.Value!;
        foreach (string line in DiagnosticLines(Path.GetFileName(options.Script), source, script.Diagnostics))
        {
            (script.HasErrors ? error : output).WriteLine(line);
        }
        if (script.HasErrors) return 1;
        output.WriteLine($"compiled {Count(script.Methods.Count, "method")}, {Count(script.Classes.Count, "class")}");
        return 0;
    }

    internal static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : noun.EndsWith('s') ? $"{count} {noun}es" : $"{count} {noun}s";

    internal static IReadOnlyList<string> DiagnosticLines(string name, string source, IReadOnlyList<Diagnostic> diagnostics)
    {
        var text = new SourceText(source);
        return diagnostics.Select(diagnostic =>
        {
            var (line, column) = text.LineColumn(diagnostic.Span.Start);
            return $"{name}:{line}:{column}: {diagnostic.Severity.ToString().ToLowerInvariant()} {diagnostic.Code}: {diagnostic.Message}";
        }).ToList();
    }
}
