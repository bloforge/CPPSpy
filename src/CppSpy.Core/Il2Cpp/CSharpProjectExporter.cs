using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Il2Cpp;

public sealed record CSharpProjectExportResult(string SolutionPath, int ProjectCount, int Count, IReadOnlyList<string> Errors);

public static class CSharpProjectExporter
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private const string CSharpProjectType = "{9A19103F-16F7-4668-BE54-9A1E7A4F7556}";
    private const string NoWarn = "CS0067;CS0105;CS0108;CS0114;CS0162;CS0164;CS0168;CS0169;CS0219;CS0414;CS0436;CS0612;CS0618;CS0626;CS0649;CS0659;CS0660;CS0661;CS0672;CS0809;CS1998";

    private sealed record Project(int Image, string Name, Guid Guid, List<int> Roots, SortedSet<int> References);

    public static Result<CSharpProjectExportResult> Export(
        Il2CppProgram program,
        MethodDecompiler decompiler,
        IReadOnlyList<int> typeDefs,
        string folder,
        bool includeBodies,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (typeDefs.Count == 0) return Result<CSharpProjectExportResult>.Fail("no scripts to export");

        string outputFolder;
        try
        {
            outputFolder = Path.GetFullPath(folder);
            Directory.CreateDirectory(outputFolder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Result<CSharpProjectExportResult>.Fail($"failed to create {folder}: {exception.Message}");
        }

        var errors = new List<string>();
        var projects = Projects(program, typeDefs, errors);
        foreach (var project in projects.Values) project.References.UnionWith(ReferencedImages(program, project, projects));
        BreakCycles(projects);

        CodeTextIndex.PrepareNames(program);
        var targets = new List<(Project Project, int TypeDef, string Relative)>();
        foreach (var project in projects.Values)
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (int root in project.Roots) targets.Add((project, root, UnityScriptsExporter.RelativePath(program, root, used)));
        }

        var budget = new ExportBudget();
        int exported = 0;
        OrderedParallel.Run(targets.Count, () =>
            {
                var workerDecompiler = decompiler.Separate();
                workerDecompiler.Renames = decompiler.Renames;
                var options = new CSharpOptions
                {
                    Annotations = true,
                    ShowAccessorMethods = false,
                    CompileSafe = true,
                    BodyWriter = includeBodies ? (method, builder, writer) => workerDecompiler.WriteBody(method, builder, writer) : null,
                };
                return (Writer: new CSharpWriter(program, options), Decompiler: workerDecompiler);
            }, (worker, i) =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (project, typeDef, relative) = targets[i];
                worker.Decompiler.BeginDocument(budget.Remaining, maxBytes: 256 * 1024, cancellationToken);
                try
                {
                    string filePath = Path.Combine(outputFolder, project.Name, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
                    File.WriteAllText(filePath, worker.Writer.WriteType(typeDef).Text, Utf8NoBom);
                    return null;
                }
                catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException
                                                   or IndexOutOfRangeException or NullReferenceException or IOException
                                                   or UnauthorizedAccessException or NotSupportedException)
                {
                    return $"{program.TypeName(typeDef, full: true)}: {exception.Message}";
                }
                finally
                {
                    worker.Decompiler.EndDocument();
                }
            }, (int i, string? error) =>
            {
                if (error is null) exported++;
                else errors.Add(error);
                if ((i + 1) % 25 == 0) progress?.Report($"exporting c# project... {i + 1:N0} / {targets.Count:N0}");
            }, cancellationToken);

        string solutionPath = Path.Combine(outputFolder, SolutionName(outputFolder) + ".sln");
        try
        {
            foreach (var project in projects.Values) WriteProject(outputFolder, project, projects);
            WriteSolution(solutionPath, projects.Values);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return Result<CSharpProjectExportResult>.Fail($"failed to write {solutionPath}: {exception.Message}");
        }

        return Result<CSharpProjectExportResult>.Ok(new CSharpProjectExportResult(solutionPath, projects.Count, exported, errors));
    }

    private static SortedDictionary<int, Project> Projects(Il2CppProgram program, IReadOnlyList<int> typeDefs, List<string> errors)
    {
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
            while (program.Types[root].DeclaringIndex >= 0 && guard++ < 32) root = program.Types[root].DeclaringIndex;
            roots.Add(root);
        }

        var projects = new SortedDictionary<int, Project>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (int root in roots)
        {
            int image = program.Types[root].ImageIndex;
            if (!projects.TryGetValue(image, out var project))
            {
                string imageName = image >= 0 && image < program.Images.Length ? program.Images[image].Name : "module.dll";
                string fileName = ModuleFileName.Pick(imageName, usedNames);
                string name = fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ? fileName[..^4] : fileName;
                project = new Project(image, name, StableGuid(name), [], []);
                projects.Add(image, project);
            }
            project.Roots.Add(root);
        }
        return projects;
    }

    private static SortedSet<int> ReferencedImages(Il2CppProgram program, Project project, SortedDictionary<int, Project> projects)
    {
        var images = new SortedSet<int>();
        var pending = new Stack<int>(project.Roots);
        var seen = new HashSet<int>();
        while (pending.Count > 0)
        {
            int typeDef = pending.Pop();
            if (typeDef < 0 || typeDef >= program.Types.Length || typeDef >= program.Meta.Types.Length || !seen.Add(typeDef)) continue;
            foreach (int nested in program.Types[typeDef].Nested) pending.Push(nested);
            foreach (int typeIndex in TypeIndices(program, typeDef)) AddImages(program, program.TypeTable.Get(typeIndex), images, 0);
        }
        images.Remove(project.Image);
        images.RemoveWhere(image => !projects.ContainsKey(image));
        return images;
    }

    private static IEnumerable<int> TypeIndices(Il2CppProgram program, int typeDef)
    {
        var meta = program.Meta;
        var definition = meta.Types[typeDef];
        yield return definition.ParentIndex;
        for (int k = 0; k < definition.InterfacesCount; k++)
            if (definition.InterfacesStart + k is var slot && slot >= 0 && slot < meta.Interfaces.Length) yield return meta.Interfaces[slot];
        foreach (int field in program.TypeFields(typeDef))
            if (field >= 0 && field < meta.Fields.Length) yield return meta.Fields[field].TypeIndex;
        foreach (int methodIndex in program.TypeMethods(typeDef))
        {
            if (methodIndex < 0 || methodIndex >= meta.Methods.Length) continue;
            var method = meta.Methods[methodIndex];
            yield return method.ReturnType;
            for (int k = 0; k < method.ParameterCount; k++)
                if (method.ParameterStart + k is var parameter && parameter >= 0 && parameter < meta.Parameters.Length) yield return meta.Parameters[parameter].TypeIndex;
        }
    }

    private static void AddImages(Il2CppProgram program, TypeRef type, SortedSet<int> images, int depth)
    {
        if (depth > 16) return;
        if (type.TypeDef >= 0 && type.TypeDef < program.Types.Length) images.Add(program.Types[type.TypeDef].ImageIndex);
        if (type.Element is { } element) AddImages(program, element, images, depth + 1);
        foreach (var argument in type.Args) AddImages(program, argument, images, depth + 1);
    }

    private static void BreakCycles(SortedDictionary<int, Project> projects)
    {
        var kept = projects.Keys.ToDictionary(image => image, _ => new SortedSet<int>());
        foreach (var project in projects.Values)
            foreach (int reference in project.References)
                if (!Reaches(kept, reference, project.Image)) kept[project.Image].Add(reference);
        foreach (var project in projects.Values)
        {
            project.References.Clear();
            project.References.UnionWith(kept[project.Image]);
        }
    }

    private static bool Reaches(Dictionary<int, SortedSet<int>> edges, int from, int to)
    {
        var pending = new Stack<int>([from]);
        var seen = new HashSet<int>();
        while (pending.Count > 0)
        {
            int image = pending.Pop();
            if (image == to) return true;
            if (!seen.Add(image) || !edges.TryGetValue(image, out var next)) continue;
            foreach (int target in next) pending.Push(target);
        }
        return false;
    }

    private static void WriteProject(string outputFolder, Project project, SortedDictionary<int, Project> projects)
    {
        var properties = new XElement("PropertyGroup",
            new XElement("TargetFramework", "netstandard2.1"),
            new XElement("LangVersion", "latest"),
            new XElement("Nullable", "disable"),
            new XElement("AssemblyName", project.Name),
            new XElement("RootNamespace", ""),
            new XElement("AllowUnsafeBlocks", "true"),
            new XElement("GenerateAssemblyInfo", "false"),
            new XElement("NoWarn", "$(NoWarn);" + NoWarn));
        var root = new XElement("Project", new XAttribute("Sdk", "Microsoft.NET.Sdk"), properties);
        if (project.References.Count > 0)
            root.Add(new XElement("ItemGroup", project.References.Select(image =>
                new XElement("ProjectReference", new XAttribute("Include", $"..\\{projects[image].Name}\\{projects[image].Name}.csproj")))));

        string projectFolder = Path.Combine(outputFolder, project.Name);
        Directory.CreateDirectory(projectFolder);
        using var writer = new StreamWriter(Path.Combine(projectFolder, project.Name + ".csproj"), false, new UTF8Encoding(false));
        writer.Write(root.ToString());
        writer.Write(Environment.NewLine);
    }

    private static void WriteSolution(string solutionPath, IEnumerable<Project> projects)
    {
        var ordered = projects.OrderBy(project => project.Name, StringComparer.Ordinal).ToList();
        var builder = new StringBuilder();
        builder.Append("\r\nMicrosoft Visual Studio Solution File, Format Version 12.00\r\n");
        builder.Append("# Visual Studio Version 17\r\n");
        builder.Append("VisualStudioVersion = 17.0.31903.59\r\n");
        builder.Append("MinimumVisualStudioVersion = 10.0.40219.1\r\n");
        foreach (var project in ordered)
        {
            builder.Append($"Project(\"{CSharpProjectType}\") = \"{project.Name}\", \"{project.Name}\\{project.Name}.csproj\", \"{Braced(project.Guid)}\"\r\n");
            builder.Append("EndProject\r\n");
        }
        builder.Append("Global\r\n");
        builder.Append("\tGlobalSection(SolutionConfigurationPlatforms) = preSolution\r\n");
        builder.Append("\t\tDebug|Any CPU = Debug|Any CPU\r\n");
        builder.Append("\t\tRelease|Any CPU = Release|Any CPU\r\n");
        builder.Append("\tEndGlobalSection\r\n");
        builder.Append("\tGlobalSection(ProjectConfigurationPlatforms) = postSolution\r\n");
        foreach (var project in ordered)
            foreach (string configuration in new[] { "Debug", "Release" })
            {
                builder.Append($"\t\t{Braced(project.Guid)}.{configuration}|Any CPU.ActiveCfg = {configuration}|Any CPU\r\n");
                builder.Append($"\t\t{Braced(project.Guid)}.{configuration}|Any CPU.Build.0 = {configuration}|Any CPU\r\n");
            }
        builder.Append("\tEndGlobalSection\r\n");
        builder.Append("\tGlobalSection(SolutionProperties) = preSolution\r\n");
        builder.Append("\t\tHideSolutionNode = FALSE\r\n");
        builder.Append("\tEndGlobalSection\r\n");
        builder.Append("EndGlobal\r\n");

        using var writer = new StreamWriter(solutionPath, false, new UTF8Encoding(false));
        writer.Write(builder.ToString());
    }

    private static string SolutionName(string outputFolder)
    {
        string name = Path.GetFileName(outputFolder.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (name.Length == 0) return "CppSpy";
        string file = ModuleFileName.Pick(name + ".sln", new HashSet<string>(StringComparer.OrdinalIgnoreCase));
        return file[..^4];
    }

    internal static Guid StableGuid(string name)
    {
        var bytes = MD5.HashData(Encoding.UTF8.GetBytes("cppspy.csproj:" + name));
        bytes[7] = (byte)((bytes[7] & 0x0F) | 0x30);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }

    private static string Braced(Guid guid) => "{" + guid.ToString().ToUpperInvariant() + "}";
}
