using System.Text;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Cli;

public static class DumpRunner
{
    public static async Task<int> RunAsync(DumpOptions options, TextWriter output, TextWriter error, CancellationToken cancellationToken = default)
    {
        string folder = Path.GetFullPath(options.Output);
        if (CheckExisting(options, folder) is { } existing)
        {
            error.WriteLine(existing);
            return 1;
        }

        var progress = new Progress<string>(output.WriteLine);
        using var workspace = await OpenAsync(options.Input, options.Metadata, output, error, cancellationToken);
        if (workspace is null) return 1;
        if (workspace.Il2Cpp is null)
        {
            error.WriteLine("no il2cpp metadata found; pass --metadata");
            return 1;
        }

        Directory.CreateDirectory(folder);
        foreach (string format in options.Formats)
        {
            cancellationToken.ThrowIfCancellationRequested();
            output.WriteLine($"exporting {format}...");
            try
            {
                await WriteFormatAsync(format, workspace, options.Input, folder, progress, cancellationToken);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                error.WriteLine($"failed to export {format}: {exception.Message}");
                return 1;
            }
            output.WriteLine($"exported {DumpFormats.FileName(format)}");
        }
        return 0;
    }

    internal static async Task<Workspace?> OpenAsync(string input, string? metadata, TextWriter log, TextWriter error, CancellationToken cancellationToken)
    {
        var progress = new Progress<string>(log.WriteLine);
        var prompts = new WorkspacePrompts(_ => null, _ => false, PickLibrary);
        log.WriteLine($"opening {PathDisplay.Mask(input)}");
        var opened = await Workspace.OpenAsync(input, prompts, cancellationToken, progress);
        if (!opened.IsOk)
        {
            error.WriteLine(opened.Error == "cancelled" ? "no libil2cpp.so found in the input" : opened.Error);
            return null;
        }
        var workspace = opened.Value!;
        if (metadata is null) return workspace;

        var attached = await workspace.AttachMetadataFileAsync(metadata, cancellationToken, progress);
        if (attached.IsOk) return workspace;
        error.WriteLine(attached.Error);
        workspace.Dispose();
        return null;
    }

    internal static string? PickLibrary(IReadOnlyList<string> libraries) =>
        libraries.Where(Il2CppLocator.LooksLikeIl2CppName).OrderByDescending(name => name.Contains("arm64-v8a", StringComparison.OrdinalIgnoreCase)).FirstOrDefault();

    private static string? CheckExisting(DumpOptions options, string folder)
    {
        if (options.Force) return null;
        foreach (string format in options.Formats)
        {
            string path = Path.Combine(folder, DumpFormats.FileName(format));
            if (File.Exists(path) || Directory.Exists(path)) return $"{DumpFormats.FileName(format)} already exists in {PathDisplay.Mask(folder)}; pass --force to replace it";
        }
        return null;
    }

    private static async Task WriteFormatAsync(string format, Workspace workspace, string input, string folder, IProgress<string> progress, CancellationToken cancellationToken)
    {
        var program = workspace.Il2Cpp!;
        string path = Path.Combine(folder, DumpFormats.FileName(format));
        switch (format)
        {
            case "cs":
                await Task.Run(() => WriteWith(path, writer => Il2CppExporter.WriteDump(program, writer, null, progress, cancellationToken)), cancellationToken);
                break;
            case "json":
                WriteText(path, Il2CppExporter.ScriptJson(workspace.Image));
                break;
            case "header":
                WriteText(path, HeaderExporter.Write(program, workspace.Decompiler!.Environment.Model, cancellationToken));
                break;
            case "ida":
                WriteText(path, Il2CppExporter.IdaScript(workspace.Image, workspace.Decompiler?.Environment.Model));
                break;
            case "ghidra":
                WriteText(path, Il2CppExporter.GhidraScript(workspace.Image, workspace.Decompiler?.Environment.Model));
                break;
            case "binja":
                WriteText(path, Il2CppExporter.BinaryNinjaScript(workspace.Image, workspace.Decompiler?.Environment.Model));
                break;
            case "rizin":
                WriteText(path, RadareScriptExporter.Build(workspace.Image));
                break;
            case "dlls":
                await Task.Run(() => DllExporter.Write(program, path, null, progress, cancellationToken), cancellationToken);
                break;
            case "strings":
                WriteText(path, StringLiteralCsv.Build(program, workspace.EnsureUsages(cancellationToken)!, cancellationToken));
                break;
            case "report":
                WriteText(path, BuildReport.Create(program, Path.GetFileName(input)));
                break;
            case "callmap":
                await Task.Run(() => WriteText(path, CallMapJson.Build(workspace.Image, cancellationToken)), cancellationToken);
                break;
        }
    }

    private static void WriteText(string path, string text) => File.WriteAllText(path, text, new UTF8Encoding(false));

    private static void WriteWith(string path, Action<TextWriter> write)
    {
        using var writer = new StreamWriter(path, false, new UTF8Encoding(false));
        write(writer);
    }
}
