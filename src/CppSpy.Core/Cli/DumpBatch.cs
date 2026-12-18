namespace CppSpy.Core.Cli;

public static class DumpBatch
{
    private static readonly string[] Extensions = [".apk", ".aab", ".xapk", ".so"];

    public static async Task<int> RunAsync(DumpOptions options, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        if (options.Metadata is not null)
        {
            error.WriteLine("--metadata cannot be used with a folder input");
            return 1;
        }
        var inputs = Inputs(options.Input);
        if (inputs.Count == 0)
        {
            error.WriteLine($"no apk, aab, xapk or so files in {PathDisplay.Mask(options.Input)}");
            return 1;
        }

        string root = Path.GetFullPath(options.Output);
        int failed = 0;
        foreach (string input in inputs)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string name = Path.GetFileName(input);
            output.WriteLine($"dumping {name}...");
            var single = new DumpOptions(input, null, Path.Combine(root, name), options.Formats, options.Force);
            if (await DumpRunner.RunAsync(single, output, error, cancellationToken) == 0) continue;
            failed++;
            error.WriteLine($"failed to dump {name}");
        }
        output.WriteLine($"dumped {inputs.Count - failed} of {inputs.Count}");
        return failed == 0 ? 0 : 1;
    }

    internal static IReadOnlyList<string> Inputs(string folder) =>
        Directory.EnumerateFiles(folder)
            .Where(path => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .OrderBy(path => Path.GetFileName(path), StringComparer.OrdinalIgnoreCase)
            .ToList();
}
