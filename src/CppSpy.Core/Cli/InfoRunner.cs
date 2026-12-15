using System.Globalization;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Cli;

public static class InfoRunner
{
    public static async Task<int> RunAsync(InfoOptions options, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        using var workspace = await DumpRunner.OpenAsync(options.Input, options.Metadata, error, error, cancellationToken);
        if (workspace is null) return 1;
        foreach (string line in Lines(workspace.Image, Path.GetFileName(options.Input))) output.WriteLine(line);
        return 0;
    }

    public static IReadOnlyList<string> Lines(BinaryImage image, string fileName)
    {
        var rows = new List<(string Name, string Value)>
        {
            ("file", fileName),
            ("architecture", image.Arch),
            ("size", $"{Count(image.Raw.Length)} bytes"),
            ("sha-256", image.Sha256),
            ("functions", Count(image.Functions.Count)),
            ("imports", Count(image.Imports.Count)),
            ("exports", Count(image.Exports.Count)),
            ("il2cpp", Il2CppState(image)),
        };
        if (image.Il2Cpp is { } program)
        {
            rows.Add(("metadata version", program.Meta.Version.ToString(CultureInfo.InvariantCulture)));
            rows.Add(("images", Count(program.Images.Length)));
            rows.Add(("types", Count(program.Types.Length)));
            rows.Add(("methods", Count(program.Methods.Length)));
            rows.Add(("fields", Count(program.Meta.Fields.Length)));
            rows.Add(("string literals", Count(program.Meta.StringLiterals.Length)));
        }

        int width = rows.Max(row => row.Name.Length) + 2;
        return rows.Select(row => (row.Name + ":").PadRight(width) + row.Value).ToList();
    }

    private static string Il2CppState(BinaryImage image)
    {
        if (image.Il2Cpp is not null) return "yes";
        return Il2CppLocator.LooksLikeIl2Cpp(image) ? "yes, no metadata loaded" : "no";
    }

    private static string Count(int value) => value.ToString(CultureInfo.InvariantCulture);
}
