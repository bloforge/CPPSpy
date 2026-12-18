namespace CppSpy.Core.Cli;

public static class RunScriptRunner
{
    public static async Task<int> RunAsync(RunScriptOptions options, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        string code;
        try
        {
            code = await File.ReadAllTextAsync(options.Script, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            error.WriteLine($"cannot read {PathDisplay.Mask(options.Script)}: {exception.Message}");
            return 1;
        }

        using var workspace = await DumpRunner.OpenAsync(options.Input, options.Metadata, error, error, cancellationToken);
        if (workspace is null) return 1;
        var result = await workspace.ScriptEngine.ExecuteAsync(code, cancellationToken);
        output.Write(result.Output);
        if (result.Error is null) return 0;
        error.WriteLine(result.Error);
        return 1;
    }
}
