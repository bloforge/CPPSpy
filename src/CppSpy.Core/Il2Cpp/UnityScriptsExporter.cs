using System.Text;
using System.Text.Json;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Il2Cpp;

public sealed record UnityScriptsExportResult(
    string OutputFolder,
    int Count,
    IReadOnlyList<string> Errors,
    IReadOnlyList<CSharpSyntaxIssue> SyntaxIssues);

public static class UnityScriptsExporter
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private const string AssemblyDefinitionName = "CppSpy.Generated";
    private const string SupportFileName = "CppSpySupport.cs";

    internal const string SupportSource = """
        internal static class CppSpy
        {
            public static object Unsupported(string reason) => throw new global::System.NotSupportedException(reason);

            public static T Unsupported<T>(string reason) => throw new global::System.NotSupportedException(reason);
        }

        """;

    public static Result<UnityScriptsExportResult> Export(
        Il2CppProgram program,
        MethodDecompiler decompiler,
        IReadOnlyList<int> typeDefs,
        string assetsFolder,
        bool includeBodies,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (typeDefs.Count == 0) return Result<UnityScriptsExportResult>.Fail("no scripts to export");

        string outputFolder;
        try
        {
            outputFolder = Path.Combine(Path.GetFullPath(assetsFolder), "CppSpy", "Generated");
            Directory.CreateDirectory(outputFolder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Result<UnityScriptsExportResult>.Fail($"failed to create Unity script folder: {exception.Message}");
        }

        CodeTextIndex.PrepareNames(program);
        var options = new CSharpOptions
        {
            Annotations = true,
            ShowAccessorMethods = false,
            CompileSafe = true,
            BodyWriter = includeBodies ? (method, builder, sourceWriter) => decompiler.WriteBody(method, builder, sourceWriter) : null,
        };

        var errors = new List<string>();
        var syntaxIssues = new List<CSharpSyntaxIssue>();
        var usedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { SupportFileName };
        var exportedFiles = new List<string>();
        var roots = new SortedSet<int>();

        foreach (int typeDef in typeDefs)
        {
            if (typeDef < 0 || typeDef >= program.Types.Length)
            {
                errors.Add($"invalid TypeDef index {typeDef}");
                continue;
            }

            int root = typeDef;
            int guard = 0;
            while (program.Types[root].DeclaringIndex >= 0 && guard++ < 32)
                root = program.Types[root].DeclaringIndex;
            roots.Add(root);
        }

        var budget = new ExportBudget();
        var targets = roots.Select(typeDef => (TypeDef: typeDef, Relative: RelativePath(program, typeDef, usedPaths))).ToList();
        OrderedParallel.Run(targets.Count, () => new CSharpWriter(program, options), (writer, i) =>
            {
                var (typeDef, relative) = targets[i];
                decompiler.BeginDocument(budget.Remaining, maxBytes: 256 * 1024, cancellationToken);
                try
                {
                    string filePath = Path.Combine(outputFolder, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);

                    var source = writer.WriteType(typeDef);
                    string shown = relative.Replace(Path.DirectorySeparatorChar, '/');
                    var issues = CSharpSourceValidator.Validate(source.Text, shown).ToList();
                    File.WriteAllText(filePath, source.Text, Utf8NoBom);
                    return (File: (string?)shown, Issues: issues, Error: (string?)null);
                }
                catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException
                                                   or IndexOutOfRangeException or NullReferenceException or IOException
                                                   or UnauthorizedAccessException or NotSupportedException)
                {
                    return (File: (string?)null, Issues: new List<CSharpSyntaxIssue>(), Error: (string?)$"{program.TypeName(typeDef, full: true)}: {exception.Message}");
                }
                finally
                {
                    decompiler.EndDocument();
                }
            }, (i, result) =>
            {
                syntaxIssues.AddRange(result.Issues);
                if (result.File is not null) exportedFiles.Add(result.File);
                if (result.Error is not null) errors.Add(result.Error);
                if ((i + 1) % 25 == 0) progress?.Report($"Exporting Unity scripts... {i + 1:N0} / {targets.Count:N0}");
            }, cancellationToken);

        try
        {
            WriteAssemblyDefinition(outputFolder);
            File.WriteAllText(Path.Combine(outputFolder, SupportFileName), SupportSource, Utf8NoBom);
            WriteReadme(outputFolder, includeBodies);
            WriteReport(outputFolder, exportedFiles, errors, syntaxIssues);
            WriteManifest(outputFolder, program.Meta.Version, includeBodies, exportedFiles);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            errors.Add($"failed to write Unity export metadata: {exception.Message}");
        }

        return Result<UnityScriptsExportResult>.Ok(
            new UnityScriptsExportResult(outputFolder, exportedFiles.Count, errors, syntaxIssues));
    }

    internal static string RelativePath(Il2CppProgram program, int typeDef, HashSet<string> used) =>
        UniquePath(used, Path.Combine(NamespacePath(program.Types[typeDef].Namespace), SafeSegment(TypeTable.StripArity(program.Names.Type(typeDef))) + ".cs"));

    private static string NamespacePath(string namespaceName)
    {
        if (string.IsNullOrWhiteSpace(namespaceName)) return string.Empty;
        return Path.Combine(namespaceName.Split('.', StringSplitOptions.RemoveEmptyEntries).Select(SafeSegment).ToArray());
    }

    private static string SafeSegment(string value)
    {
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        const string crossPlatformInvalid = "<>:\"/\\|?*";
        var builder = new StringBuilder(value.Length);
        foreach (char character in value)
            builder.Append(invalid.Contains(character) || crossPlatformInvalid.Contains(character) || char.IsControl(character) ? '_' : character);

        string result = builder.ToString().Trim().TrimEnd('.');
        if (result.Length == 0) result = "_";
        string stem = result.Split('.')[0];
        if (stem.Equals("CON", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("PRN", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("AUX", StringComparison.OrdinalIgnoreCase)
            || stem.Equals("NUL", StringComparison.OrdinalIgnoreCase)
            || Enumerable.Range(1, 9).Any(i => stem.Equals($"COM{i}", StringComparison.OrdinalIgnoreCase)
                                               || stem.Equals($"LPT{i}", StringComparison.OrdinalIgnoreCase)))
            result = "_" + result;
        return result;
    }

    private static string UniquePath(HashSet<string> used, string relativePath)
    {
        if (used.Add(relativePath)) return relativePath;
        string directory = Path.GetDirectoryName(relativePath) ?? string.Empty;
        string extension = Path.GetExtension(relativePath);
        string name = Path.GetFileNameWithoutExtension(relativePath);
        for (int suffix = 2; ; suffix++)
        {
            string candidateName = $"{name}_{suffix}{extension}";
            string candidate = directory.Length == 0 ? candidateName : Path.Combine(directory, candidateName);
            if (used.Add(candidate)) return candidate;
        }
    }

    private static void WriteAssemblyDefinition(string outputFolder)
    {
        var definition = new
        {
            name = AssemblyDefinitionName,
            rootNamespace = "",
            references = Array.Empty<string>(),
            includePlatforms = Array.Empty<string>(),
            excludePlatforms = Array.Empty<string>(),
            allowUnsafeCode = false,
            overrideReferences = false,
            precompiledReferences = Array.Empty<string>(),
            autoReferenced = true,
            defineConstraints = Array.Empty<string>(),
            versionDefines = Array.Empty<object>(),
            noEngineReferences = false
        };
        string json = JsonSerializer.Serialize(definition, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(outputFolder, AssemblyDefinitionName + ".asmdef"), json + Environment.NewLine, Utf8NoBom);
    }

    private static void WriteReadme(string outputFolder, bool includeBodies)
    {
        string bodyNote = includeBodies
            ? "Method bodies are best-effort reconstructions from native code. Unrecovered or unsupported bodies throw NotSupportedException so missing behavior is explicit."
            : "Method bodies are empty placeholders because body reconstruction was not requested.";
        string readme = $"""
            # CPPSpy Unity scripts

            This folder contains C# declarations reconstructed from IL2CPP metadata.

            - These files are not the original Unity project or original C# source.
            - {bodyNote}
            - Types from assemblies that were not exported, and project-specific Unity or package references, may still need to be supplied.
            - cppspy-export-report.md contains syntax diagnostics and export errors.
            - Syntax validation checks C# parsing only; it does not prove that Unity can compile or run the scripts.

            Import this folder under a Unity project's Assets/CppSpy/Generated directory, or export directly into that project's Assets folder.
            """;
        File.WriteAllText(Path.Combine(outputFolder, "README.md"), readme, Utf8NoBom);
    }

    private static void WriteReport(
        string outputFolder,
        IReadOnlyList<string> files,
        IReadOnlyList<string> errors,
        IReadOnlyList<CSharpSyntaxIssue> syntaxIssues)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# CPPSpy Unity script export report");
        builder.AppendLine();
        builder.AppendLine($"- Exported C# files: {files.Count}");
        builder.AppendLine($"- Export errors: {errors.Count}");
        builder.AppendLine($"- C# syntax errors: {syntaxIssues.Count}");
        builder.AppendLine();
        builder.AppendLine("Syntax validation is parser-only. Unity semantic compilation, assembly references, and runtime behavior are not verified.");
        builder.AppendLine();
        builder.AppendLine("## Exported files");
        foreach (string file in files.OrderBy(value => value, StringComparer.Ordinal)) builder.AppendLine($"- {file}");

        if (errors.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("## Export errors");
            foreach (string error in errors) builder.AppendLine($"- {error}");
        }

        if (syntaxIssues.Count > 0)
        {
            builder.AppendLine();
            builder.AppendLine("## C# syntax errors");
            foreach (var issue in syntaxIssues)
                builder.AppendLine($"- {issue.FilePath}:{issue.Line}:{issue.Column} ({issue.Id}) {issue.Message}");
        }
        else
        {
            builder.AppendLine();
            builder.AppendLine("No C# syntax errors were detected.");
        }

        File.WriteAllText(Path.Combine(outputFolder, "cppspy-export-report.md"), builder.ToString(), Utf8NoBom);
    }

    private static void WriteManifest(string outputFolder, int metadataVersion, bool includeBodies, IReadOnlyList<string> files)
    {
        var manifest = new
        {
            generator = "CPPSpy",
            metadataVersion,
            includeBodies,
            files = files.OrderBy(value => value, StringComparer.Ordinal).ToArray()
        };
        string json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(Path.Combine(outputFolder, "cppspy-export.json"), json + Environment.NewLine, Utf8NoBom);
    }
}
