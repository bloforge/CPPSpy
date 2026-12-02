using System.Text;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Il2Cpp;

public sealed record ScriptExportResult(int Count, IReadOnlyList<string> Errors, IReadOnlyList<CSharpSyntaxIssue>? SyntaxIssues = null);

public static class ScriptExporter
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static Result<ScriptExportResult> ExportScripts(Il2CppProgram program, MethodDecompiler decompiler, IReadOnlyList<int> typeDefs, string destFolder,
        bool includeBodies, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (typeDefs.Count == 0) return Result<ScriptExportResult>.Fail("no scripts to export");
        try { Directory.CreateDirectory(destFolder); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException) { return Result<ScriptExportResult>.Fail($"failed to create {destFolder}: {exception.Message}"); }

        var csWriter = new CSharpWriter(program, new CSharpOptions
        {
            Annotations = true,
            ShowAccessorMethods = false,
            BodyWriter = includeBodies ? (m, sb, w) => decompiler.WriteBody(m, sb, w) : null,
        });
        var cppWriter = new CppWriter(program, decompiler);

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();
        var syntaxIssues = new List<CSharpSyntaxIssue>();
        int processed = 0, exported = 0;
        decompiler.BeginDocument(TimeSpan.FromMinutes(10), maxBytes: 256 * 1024);
        try
        {
            foreach (int typeDef in typeDefs)
            {
                ct.ThrowIfCancellationRequested();
                processed++;
                string baseName = UniqueName(used, FileNameFor(program, typeDef));
                try
                {
                    var csharpSource = csWriter.WriteType(typeDef);
                    syntaxIssues.AddRange(CSharpSourceValidator.Validate(csharpSource.Text, baseName + ".cs"));
                    File.WriteAllText(Path.Combine(destFolder, baseName + ".cs"), csharpSource.Text, Utf8NoBom);

                    var cppSource = cppWriter.WriteType(typeDef, includeBodies);
                    File.WriteAllText(Path.Combine(destFolder, baseName + ".cpp"), cppSource.Text, Utf8NoBom);
                    exported++;
                }
                catch (Exception caughtException) when (caughtException is InvalidOperationException or ArgumentException or KeyNotFoundException or IndexOutOfRangeException
                                               or NullReferenceException or IOException or UnauthorizedAccessException)
                {
                    errors.Add($"{program.TypeName(typeDef, full: true)}: {caughtException.Message}");
                }
                if (processed % 25 == 0) progress?.Report($"Exporting scripts... {processed:N0} / {typeDefs.Count:N0}");
            }
        }
        finally { decompiler.EndDocument(); }
        return Result<ScriptExportResult>.Ok(new ScriptExportResult(exported, errors, syntaxIssues));
    }

    private static string FileNameFor(Il2CppProgram program, int typeDef)
    {
        string name = TypeTable.StripArity(program.Names.Type(typeDef));
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Length == 0 ? "_" : name;
    }

    private static string UniqueName(HashSet<string> used, string name)
    {
        if (used.Add(name)) return name;
        for (int i = 2; ; i++)
            if (used.Add($"{name}_{i}")) return $"{name}_{i}";
    }
}
