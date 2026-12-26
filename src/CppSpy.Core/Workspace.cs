using CppSpy.Core.Decompiler;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Packages;
using CppSpy.Core.Scripting;
using CppSpy.Core.Scripting.Apk;
using CppSpy.Core.Scripting.Metadata;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Patching;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core;

public sealed record WorkspacePrompts(
    Func<string, string?> LocateBinary,
    Func<string, bool> ConfirmMismatch,
    Func<IReadOnlyList<string>, string?>? ChooseEntry = null);

public sealed class Workspace : IDisposable
{
    public const string MetaIl2CppMetadata = "il2cpp_metadata";
    public const string MetaOpenTabs = "open_tabs";

    private SearchIndex? _search;
    private ScriptEngine? _scriptEngine;
    private bool _edited;

    private Workspace(BinaryImage image, Project project)
    {
        Image = image;
        Project = project;
        project.Changed += () => _edited = true;
    }

    internal static Workspace Attach(BinaryImage image, Project project) => new(image, project);

    public BinaryImage Image { get; }
    public Project Project { get; private set; }

    public string? ArchivePath { get; private set; }

    public IReadOnlyList<PackageFile> PackageFiles { get; private set; } = Array.Empty<PackageFile>();

    public string? MetadataPath { get; private set; }

    public byte[]? MetadataBytes { get; private set; }

    public MetadataRecoveryReport? MetadataRecovery { get; private set; }

    public string? MetadataError { get; private set; }

    public string MetadataProblem()
    {
        string cause = MetadataError is { } error ? $"global-metadata.dat could not be used: {error}"
            : EncryptedData.Size(Image) is > 0 and var size ? $"No readable global-metadata.dat was found, and the library holds {size / 1048576.0:N1} MB of data that looks encrypted. The game was probably protected, and its metadata is hidden or encrypted."
            : ArchivePath is not null ? "This package has no global-metadata.dat."
            : "No global-metadata.dat was found next to this library.";
        return cause + "\n\nClass, method and field names and the C# view are not available without it. Functions, assembly and native strings still work." +
               "\n\nIf you have the global-metadata.dat of this exact build, use File > Load global-metadata.dat. CPPSpy does not decrypt protected files.";
    }

    public bool NeedsMetadata => Il2CppLocator.LooksLikeIl2Cpp(Image) && Image.Il2Cpp is null;

    public Il2CppProgram? Il2Cpp => Image.Il2Cpp;

    public bool HasUnsavedChanges => Project.FilePath is null && _edited;

    public IReadOnlyList<TabKey> SavedTabs => TabKey.Decode(Project.GetMeta(MetaOpenTabs));

    public void SaveTabs(IEnumerable<TabKey> tabs)
    {
        if (Project.FilePath is null) return;
        Project.SetMeta(MetaOpenTabs, TabKey.Encode(tabs));
    }

    public ScriptEngine ScriptEngine => _scriptEngine ??= new ScriptEngine(Image);

    public SearchIndex? Search => _search;
    public bool SearchReady => _search is not null;
    public event Action? SearchIndexed;

    private CSharpWriter? _writer;

    public Func<int, IReadOnlyDictionary<string, string>> VariableRenamesFor => index => Decompiler?.Renames.ForMethod(index) ?? new Dictionary<string, string>();

    public CSharpOptions CSharpOptions => _csOptions ??= new CSharpOptions { BodyWriter = (method, builder, writer) => Decompiler?.WriteBody(method, builder, writer) ?? false };
    private CSharpOptions? _csOptions;

    private MethodDecompiler? _decompiler;

    public MethodDecompiler? Decompiler
    {
        get
        {
            if (Il2Cpp is not { } program) return null;
            if (_decompiler is null || !ReferenceEquals(_decompiler.Program, program)) _decompiler = new MethodDecompiler(program) { Renames = VariableRenames.Load(Project.GetMeta(VariableRenames.MetaKey)) };
            return _decompiler;
        }
    }

    public CSharpWriter? CSharp => Il2Cpp is null ? null : _writer ??= new CSharpWriter(Il2Cpp, CSharpOptions);

    private UsageIndex? _usages;

    public UsageIndex? CurrentUsages => _usages is { } usages && usages.IsCurrentFor(Image) ? usages : null;

    public UsageIndex? EnsureUsages(CancellationToken cancellationToken = default)
    {
        if (Il2Cpp is not { } program) return null;
        if (CurrentUsages is { } current) return current;
        var built = UsageIndex.Build(program, cancellationToken);
        _usages = built;
        return built;
    }

    public static async Task<Result<Workspace>> OpenAsync(string path, WorkspacePrompts prompts, CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        if (path.EndsWith(".cppspy", StringComparison.OrdinalIgnoreCase))
            return await OpenProjectAsync(path, prompts, cancellationToken, progress);
        if (ApkArchive.IsArchivePath(path))
            return await OpenArchiveAsync(path, null, prompts, cancellationToken, progress: progress);
        return await OpenBinaryAsync(path, prompts, cancellationToken, progress);
    }

    private static async Task<Result<Workspace>> OpenBinaryAsync(string path, WorkspacePrompts prompts, CancellationToken cancellationToken, IProgress<string>? progress)
    {
        string? metadata = Il2CppLocator.LooksLikeIl2CppName(path) && !File.Exists(path + ".cppspy") ? Il2CppLocator.FindMetadata(path) : null;
        byte[]? metadataBytes = null;
        Task<Result<Il2CppProgram>>? program = null;
        var loaded = await Task.Run(() =>
        {
            progress?.Report($"reading {Path.GetFileName(path)}");
            var result = ElfLoader.Load(path);
            if (!result.IsOk) return result;
            if (metadata is not null && Il2CppLocator.LooksLikeIl2Cpp(result.Value!) && ReadMetadata(metadata) is { } bytes)
            {
                metadataBytes = bytes;
                program = Task.Run(() => ReadProgram(result.Value!, bytes, progress), cancellationToken);
            }
            Analyzer.Run(result.Value!, CppFiltDemangler.TryCreate(), cancellationToken, progress, buildXRefs: false);
            return result;
        }, cancellationToken);
        if (!loaded.IsOk) return Result<Workspace>.Fail(loaded.Error!);
        var image = loaded.Value!;

        var project = TryOpenSibling(path + ".cppspy", image, prompts);
        var early = metadataBytes is null || program is null ? null : new EarlyMetadata(metadata!, metadataBytes, program);
        return await FinishAsync(image, project ?? Project.Create(image).Unwrap(), archivePath: null, cancellationToken, early: early, progress: progress);
    }

    private sealed record EarlyMetadata(string Path, byte[] Bytes, Task<Result<Il2CppProgram>> Program);

    private static byte[]? ReadMetadata(string path)
    {
        try { return File.ReadAllBytes(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { return null; }
    }

    private static async Task<Result<Workspace>> OpenArchiveAsync(string archivePath, string? entry, WorkspacePrompts prompts, CancellationToken cancellationToken, Project? project = null, IProgress<string>? progress = null)
    {
        var opened = ApkArchive.Open(archivePath);
        if (!opened.IsOk) return Result<Workspace>.Fail(opened.Error!);
        using var archive = opened.Value!;

        progress?.Report($"looking inside {Path.GetFileName(archivePath)}");
        entry ??= await Task.Run(archive.DefaultLibrary, cancellationToken);
        if (entry is null)
        {
            var libraries = await Task.Run(archive.NativeLibraries, cancellationToken);
            if (libraries.Count == 0) return Result<Workspace>.Fail($"no arm64-v8a or x86_64 native libraries in {PathDisplay.Mask(archivePath)}");
            entry = prompts.ChooseEntry?.Invoke(libraries);
            if (entry is null) return Result<Workspace>.Fail("cancelled");
        }
        progress?.Report($"reading {Path.GetFileName(entry)}");
        var libraryRead = await Task.Run(() => archive.Read(entry), cancellationToken);
        if (!libraryRead.IsOk) return Result<Workspace>.Fail(libraryRead.Error!);
        byte[] libraryBytes = libraryRead.Value!;
        string? metaEntry = Il2CppLocator.LooksLikeIl2CppName(entry) ? await Task.Run(archive.MetadataEntry, cancellationToken) : null;
        byte[]? metadataBytes = null;
        if (metaEntry is not null)
        {
            string metadataName = metaEntry;
            var metadataRead = await Task.Run(() => archive.Read(metadataName), cancellationToken);
            if (metadataRead.IsOk) metadataBytes = metadataRead.Value;
            else { progress?.Report(metadataRead.Error!); metaEntry = null; }
        }
        string display = archivePath + "!/" + entry;

        Task<Result<Il2CppProgram>>? program = null;
        var loaded = await Task.Run(() =>
        {
            var result = ElfLoader.Load(libraryBytes, display);
            if (result.IsOk && metadataBytes is { } bytes && Il2CppLocator.LooksLikeIl2Cpp(result.Value!)) program = Task.Run(() => ReadProgram(result.Value!, bytes, progress), cancellationToken);
            if (result.IsOk) Analyzer.Run(result.Value!, CppFiltDemangler.TryCreate(), cancellationToken, progress, buildXRefs: false);
            return result;
        }, cancellationToken);
        if (!loaded.IsOk) return Result<Workspace>.Fail(loaded.Error!);
        var image = loaded.Value!;

        string projectPath = archivePath + "." + Path.GetFileName(entry) + ".cppspy";
        if (project is not null && !project.Matches(image) &&
            !prompts.ConfirmMismatch("This project was created for a different build of the library (SHA-256 differs).\nAddresses may not line up. Open it anyway?"))
        {
            project.Dispose();
            return Result<Workspace>.Fail("project cancelled: binary does not match");
        }
        project ??= TryOpenSibling(projectPath, image, prompts) ?? Project.Create(image).Unwrap();
        program ??= metadataBytes is null ? null : Task.Run(() => ReadProgram(image, metadataBytes, progress), cancellationToken);
        var early = metadataBytes is null ? null : new EarlyMetadata(metaEntry is null ? "global-metadata.dat" : archivePath + "!/" + metaEntry, metadataBytes, program!);
        var files = await Task.Run(archive.Files, cancellationToken);
        var finished = await FinishAsync(image, project, archivePath, cancellationToken, early, progress);
        if (finished.IsOk) finished.Value!.PackageFiles = files;
        return finished;
    }

    public Result<byte[]> ReadPackageFile(string name)
    {
        if (ArchivePath is not { } archivePath) return Result<byte[]>.Fail("no package is open");
        var opened = ApkArchive.Open(archivePath);
        if (!opened.IsOk) return Result<byte[]>.Fail(opened.Error!);
        using var archive = opened.Value!;
        return archive.Read(name);
    }

    public Result<bool> ExportPackageFile(string name, string path)
    {
        if (ArchivePath is { } archivePath && string.Equals(Path.GetFullPath(archivePath), Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase))
            return Result<bool>.Fail($"cannot write over {PathDisplay.Mask(path)}, which is open in cppspy");
        if (ArchivePath is null) return Result<bool>.Fail("no package is open");
        var opened = ApkArchive.Open(ArchivePath);
        if (!opened.IsOk) return Result<bool>.Fail(opened.Error!);
        using var archive = opened.Value!;
        if (archive.EntryLength(name) is null) return Result<bool>.Fail($"'{name}' not found in {PathDisplay.Mask(ArchivePath)}");
        return WriteExport(path, stream =>
        {
            var copied = archive.CopyTo(name, stream);
            if (!copied.IsOk) throw new IOException(copied.Error);
        });
    }

    private static Project? TryOpenSibling(string siblingPath, BinaryImage image, WorkspacePrompts prompts)
    {
        if (!File.Exists(siblingPath)) return null;
        var opened = Project.Open(siblingPath);
        if (!opened.IsOk) return null;
        var project = opened.Value!;
        if (!project.Matches(image) &&
            !prompts.ConfirmMismatch($"'{Path.GetFileName(siblingPath)}' was created for a different build of this file.\nLoad its comments, renames and patches anyway?"))
        {
            project.Dispose();
            return null;
        }
        return project;
    }

    private static async Task<Result<Workspace>> OpenProjectAsync(string path, WorkspacePrompts prompts, CancellationToken cancellationToken, IProgress<string>? progress)
    {
        var opened = Project.Open(path);
        if (!opened.IsOk) return Result<Workspace>.Fail(opened.Error!);
        var project = opened.Value!;

        string binary = project.BinaryPath;
        int bang = binary.IndexOf("!/", StringComparison.Ordinal);
        if (bang > 0)
        {
            string archive = binary[..bang], entry = binary[(bang + 2)..];
            if (!File.Exists(archive))
            {
                string? located = prompts.LocateBinary($"The archive for this project was not found:\n{PathDisplay.Mask(archive)}\n\nLocate it?");
                if (located is null) { project.Dispose(); return Result<Workspace>.Fail("project cancelled: archive not found"); }
                archive = located;
            }
            return await OpenArchiveAsync(archive, entry, prompts, cancellationToken, project, progress);
        }

        if (!File.Exists(binary))
        {
            string? located = prompts.LocateBinary($"The binary for this project was not found:\n{PathDisplay.Mask(binary)}\n\nLocate it?");
            if (located is null) { project.Dispose(); return Result<Workspace>.Fail("project cancelled: binary not found"); }
            binary = located;
        }

        var loaded = await Task.Run(() => Analyzer.LoadAndAnalyze(binary, CppFiltDemangler.TryCreate(), cancellationToken, progress, buildXRefs: false), cancellationToken);
        if (!loaded.IsOk) { project.Dispose(); return Result<Workspace>.Fail(loaded.Error!); }
        var image = loaded.Value!;

        if (!project.Matches(image) &&
            !prompts.ConfirmMismatch("This project was created for a different build of the binary (SHA-256 differs).\nAddresses may not line up. Open it anyway?"))
        {
            project.Dispose();
            return Result<Workspace>.Fail("project cancelled: binary does not match");
        }
        return await FinishAsync(image, project, archivePath: null, cancellationToken, progress: progress);
    }

    private static async Task<Result<Workspace>> FinishAsync(BinaryImage image, Project project, string? archivePath, CancellationToken cancellationToken,
                                                             EarlyMetadata? early = null, IProgress<string>? progress = null)
    {
        var workspace = new Workspace(image, project) { ArchivePath = archivePath };

        if (Il2CppLocator.LooksLikeIl2Cpp(image))
        {
            string? remembered = project.GetMeta(MetaIl2CppMetadata);
            if (archivePath is null && remembered is not null && remembered != early?.Path && File.Exists(remembered)) early = null;
            else remembered = null;
            if (early is not null)
            {
                workspace.MetadataError = (await workspace.AttachAsync(early.Bytes, early.Path, false, cancellationToken, progress, early.Program)).Error;
                if (workspace.MetadataError is not null)
                {
                    workspace.MetadataPath = early.Path;
                    workspace.MetadataBytes = (byte[])early.Bytes.Clone();
                }
            }
            else if (archivePath is null && (remembered ?? Il2CppLocator.FindMetadata(image.Path)) is { } found)
                workspace.MetadataError = (await workspace.AttachFileAsync(found, false, cancellationToken, progress)).Error;
        }

        project.ApplyTo(image);
        await Task.Run(() => Analyzer.BuildXRefs(image, cancellationToken, progress), cancellationToken);
        workspace._edited = false;
        return Result<Workspace>.Ok(workspace);
    }

    public Task<Result<ApplyStats>> AttachMetadataFileAsync(string path, CancellationToken cancellationToken = default, IProgress<string>? progress = null) =>
        AttachFileAsync(path, true, cancellationToken, progress);

    private async Task<Result<ApplyStats>> AttachFileAsync(string path, bool buildXRefs, CancellationToken cancellationToken, IProgress<string>? progress)
    {
        byte[] data;
        try { data = await File.ReadAllBytesAsync(path, cancellationToken); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<ApplyStats>.Fail($"failed to read '{path}': {exception.Message}");
        }
        return await AttachAsync(data, path, buildXRefs, cancellationToken, progress);
    }

    public Task<Result<ApplyStats>> AttachMetadataAsync(byte[] data, string displayPath, CancellationToken cancellationToken = default, IProgress<string>? progress = null) =>
        AttachAsync(data, displayPath, true, cancellationToken, progress);

    private static Result<Il2CppProgram> ReadProgram(BinaryImage image, byte[] data, IProgress<string>? progress)
    {
        progress?.Report("Reading global-metadata.dat...");
        var parsed = MetadataParser.Parse(data);
        if (!parsed.IsOk) return Result<Il2CppProgram>.Fail(parsed.Error!);
        foreach (var warning in parsed.Value!.Warnings) progress?.Report(warning);
        progress?.Report($"Locating IL2CPP registration tables ({parsed.Value!.Types.Length:N0} types, {parsed.Value.Methods.Length:N0} methods)...");
        return Il2CppProgram.Build(image, parsed.Value!);
    }

    private async Task<Result<ApplyStats>> AttachAsync(byte[] data, string displayPath, bool buildXRefs, CancellationToken cancellationToken, IProgress<string>? progress, Task<Result<Il2CppProgram>>? started = null)
    {
        var program = await (started ?? Task.Run(() => ReadProgram(Image, data, progress), cancellationToken));
        if (!program.IsOk) return Result<ApplyStats>.Fail(program.Error!);
        var result = await Task.Run(() =>
        {
            progress?.Report("Naming managed methods...");
            var stats = Il2CppApplier.Apply(Image, program.Value!);
            if (stats.FunctionsCreated > 0 && buildXRefs) Analyzer.BuildXRefs(Image, cancellationToken, progress);
            return Result<ApplyStats>.Ok(stats);
        }, cancellationToken);

        if (result.IsOk)
        {
            MetadataPath = displayPath;
            MetadataBytes = data;
            MetadataRecovery = null;
            _writer = null;
            Project.SetMeta(MetaIl2CppMetadata, displayPath);
            if (Image.Il2Cpp is { } loaded) foreach (var (index, text) in LiteralEdits()) loaded.Meta.LiteralOverrides[index] = text;
            if (Image.Il2Cpp is { } named) FieldNameSuggestions.Reapply(named, FieldNameEdits());

            _search?.Dispose();
            _search = null;
        }
        return result;
    }

    public Result<string> RenameVariable(int methodIndex, string originalName, string newName, IEnumerable<string> namesInMethod)
    {
        if (Decompiler is not { } decompiler) return Result<string>.Fail("no program loaded");
        var result = decompiler.Renames.Rename(methodIndex, originalName, newName, namesInMethod);
        if (!result.IsOk) return result;
        Project.SetMeta(VariableRenames.MetaKey, decompiler.Renames.Save() ?? "");
        return result;
    }

    private const string MetaLiteralEdits = "literal_edits";

    public Dictionary<int, string> LiteralEdits()
    {
        var json = Project.GetMeta(MetaLiteralEdits);
        if (string.IsNullOrEmpty(json)) return new();
        try { return System.Text.Json.JsonSerializer.Deserialize<Dictionary<int, string>>(json) ?? new(); }
        catch (System.Text.Json.JsonException) { return new(); }
    }

    private const string MetaFieldNames = "field_names";

    public IReadOnlyList<FieldNameSuggestion> SuggestFieldNames() =>
        Il2Cpp is { } program ? FieldNameSuggestions.Suggest(program) : Array.Empty<FieldNameSuggestion>();

    public Dictionary<string, string> FieldNameEdits()
    {
        var json = Project.GetMeta(MetaFieldNames);
        var edits = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(json)) return edits;
        Dictionary<string, string?>? stored;
        try { stored = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string?>>(json); }
        catch (System.Text.Json.JsonException) { return edits; }
        if (stored is null) return edits;
        foreach (var (key, name) in stored)
            if (!string.IsNullOrWhiteSpace(name)) edits[key] = name;
        return edits;
    }

    public void SetFieldNames(IReadOnlyList<(int Field, string Key, string? Name)> changes)
    {
        var edits = FieldNameEdits();
        foreach (var (field, key, name) in changes)
        {
            if (name is null) edits.Remove(key); else edits[key] = name;
            if (Il2Cpp is not { } program) continue;
            if (name is null) program.Names.FieldOverrides.Remove(field); else program.Names.FieldOverrides[field] = name;
        }
        Project.SetMeta(MetaFieldNames, System.Text.Json.JsonSerializer.Serialize(edits));
        _writer = null;
    }

    public void SetLiteral(int index, string? text)
    {
        var edits = LiteralEdits();
        if (text is null) edits.Remove(index); else edits[index] = text;
        Project.SetMeta(MetaLiteralEdits, System.Text.Json.JsonSerializer.Serialize(edits));
        if (Il2Cpp is not { } program) return;
        if (text is null) program.Meta.LiteralOverrides.Remove(index); else program.Meta.LiteralOverrides[index] = text;
        _writer = null;
    }

    public Result<bool> ExportMetadata(string path)
    {
        var patched = PatchedMetadata();
        if (!patched.IsOk) return Result<bool>.Fail(patched.Error!);
        return WriteExport(path, stream => stream.Write(patched.Value!));
    }

    private Result<byte[]> PatchedMetadata()
    {
        if (MetadataBytes is null) return Result<byte[]>.Fail("no il2cpp metadata loaded");
        return LiteralPatcher.Apply(MetadataBytes, LiteralEdits());
    }

    public Result<Il2CppMetadata> SaveRepairedMetadata(string path, IReadOnlyDictionary<int, string> edits)
    {
        if (MetadataBytes is not { } bytes) return Result<Il2CppMetadata>.Fail("no il2cpp metadata loaded");
        var patched = LiteralPatcher.Apply(bytes, edits);
        if (!patched.IsOk) return Result<Il2CppMetadata>.Fail(patched.Error!);
        var written = WriteExport(path, stream => stream.Write(patched.Value!));
        if (!written.IsOk) return Result<Il2CppMetadata>.Fail(written.Error!);
        byte[] saved;
        try { saved = File.ReadAllBytes(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<Il2CppMetadata>.Fail($"failed to read {PathDisplay.Mask(path)} back: {exception.Message}");
        }
        var parsed = MetadataParser.Parse(saved);
        return parsed.IsOk ? parsed : Result<Il2CppMetadata>.Fail($"saved file does not parse: {parsed.Error}");
    }

    public void MarkMetadataRecovered(MetadataRecoveryReport report) => MetadataRecovery = report;

    public Result<DeobfuscationStats> ApplyDeobfuscationMap(string path)
    {
        if (Il2Cpp is not { } program) return Result<DeobfuscationStats>.Fail("no il2cpp metadata loaded");
        byte[] data;
        try { data = File.ReadAllBytes(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<DeobfuscationStats>.Fail($"failed to read '{PathDisplay.Mask(path)}': {exception.Message}");
        }

        return ApplyDeobfuscationMap(program, data);
    }

    public Result<DeobfuscationStats> ApplyDeobfuscationMap(byte[] data) =>
        Il2Cpp is { } program ? ApplyDeobfuscationMap(program, data) : Result<DeobfuscationStats>.Fail("no il2cpp metadata loaded");

    private Result<DeobfuscationStats> ApplyDeobfuscationMap(Il2CppProgram program, byte[] data)
    {
        var result = DeobfuscationMap.Apply(program, data);
        if (!result.IsOk) return result;

        foreach (var function in Image.Functions)
        {
            if (function.Il2CppMethod >= 0 && function.Il2CppMethod < program.Methods.Length) function.Demangled = program.MethodDisplay(program.Methods[function.Il2CppMethod]);
            else if (function.Il2CppGeneric >= 0 && function.Il2CppGeneric < program.GenericMethods.Length) function.Demangled = program.GenericMethodDisplay(program.GenericMethods[function.Il2CppGeneric]);
        }
        program.ResetIndex();
        _writer = null;
        _decompiler = null;
        _search?.Dispose();
        _search = null;
        return result;
    }

    public async Task BuildSearchIndexAsync()
    {
        var index = await Task.Run(() =>
        {
            var searchIndex = new SearchIndex();
            searchIndex.Build(Image);
            return searchIndex;
        });
        _search?.Dispose();
        _search = index;
        SearchIndexed?.Invoke();
    }

    public Result<bool> SaveProjectAs(string path)
    {
        var result = Project.SaveAs(path);
        if (result.IsOk) _edited = false;
        return result;
    }

    public void SetComment(ulong address, string? text)
    {
        text = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        Project.SetComment(address, text);
        if (text is null) Image.Comments.Remove(address); else Image.Comments[address] = text;
        if (Image.FunctionAt(address) is { } function && function.IsDisassembled)
            foreach (var i in function.Instructions.Where(i => i.Addr == address)) i.Comment = text ?? "";
        if (text is not null) _search?.Add(HitKind.Comment, address, text);
    }

    public void RenameFunction(Function function, string? newName)
    {
        newName = newName?.Trim();
        if (string.IsNullOrEmpty(newName) || newName == function.Name) newName = null;
        Project.SetRename(function.Name, newName);
        function.UserName = newName;
        if (newName is not null) _search?.Add(HitKind.Symbol, function.Addr, newName);
    }

    public bool IsBookmarked(ulong address) => Project.HasBookmark(address);

    public bool ToggleBookmark(ulong address, string label)
    {
        if (IsBookmarked(address)) { Project.RemoveBookmark(address); return false; }
        Project.SetBookmark(address, label);
        return true;
    }

    public Result<Patch> PatchBytes(ulong address, byte[] bytes)
    {
        if (Image.VaddrToOffset(address) is not { } fileOffset)
            return Result<Patch>.Fail($"address 0x{address:X} is not mapped in the file");
        var result = Patcher.Apply(Image, (long)fileOffset, bytes);
        if (result.IsOk) AfterPatch(result.Value!);
        return result;
    }

    public Result<Patch> PatchAssembly(ulong address, string assembly)
    {
        var result = Patcher.PatchAssembly(Image, address, assembly);
        if (result.IsOk) AfterPatch(result.Value!);
        return result;
    }

    private const string MetaCustomHooks = "custom_hooks";
    private const string MetaHooks = "hooks";

    public List<CustomHook> CustomHooks()
    {
        var json = Project.GetMeta(MetaCustomHooks);
        if (string.IsNullOrEmpty(json)) return new();
        try { return System.Text.Json.JsonSerializer.Deserialize<List<CustomHook>>(json) ?? new(); }
        catch (System.Text.Json.JsonException) { return new(); }
    }

    private void SaveCustomHooks(List<CustomHook> hooks)
    {
        _revision++;
        Project.SetMeta(MetaCustomHooks, System.Text.Json.JsonSerializer.Serialize(hooks));
    }

    private const string MetaNotes = "notes";

    public Dictionary<string, string> Notes()
    {
        var json = Project.GetMeta(MetaNotes);
        var notes = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(json)) return notes;
        Dictionary<string, string?>? stored;
        try { stored = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string?>>(json); }
        catch (System.Text.Json.JsonException) { return notes; }
        if (stored is null) return notes;
        foreach (var (key, text) in stored)
            if (NoteText.Clean(text) is { } clean) notes[key] = clean;
        return notes;
    }

    public void SetNote(string key, string? text)
    {
        var notes = Notes();
        if (NoteText.Clean(text) is { } clean) notes[key] = clean;
        else notes.Remove(key);
        Project.SetMeta(MetaNotes, System.Text.Json.JsonSerializer.Serialize(notes));
    }

    private List<HookRecord>? _hooks;

    public int HookCount => LoadHooks().Count;

    public List<HookRecord> Hooks() => new(LoadHooks());

    private List<HookRecord> LoadHooks()
    {
        if (_hooks is not null) return _hooks;
        var json = Project.GetMeta(MetaHooks);
        if (string.IsNullOrEmpty(json)) return _hooks = new();
        try { return _hooks = System.Text.Json.JsonSerializer.Deserialize<List<HookRecord>>(json) ?? new(); }
        catch (System.Text.Json.JsonException) { return _hooks = new(); }
    }

    private int _revision;

    private void SaveHooks(List<HookRecord> hooks)
    {
        _revision++;
        Project.SetMeta(MetaHooks, System.Text.Json.JsonSerializer.Serialize(hooks));
        _hooks = new(hooks);
    }

    public bool IsPatched(ulong address, int length) =>
        Image.VaddrToOffset(address) is { } offset && Overlaps((long)offset, length);

    public Result<HookRecord> ApplyHook(HookKind kind, string name, string detail, ulong target, IReadOnlyList<(ulong Address, byte[] Bytes)> writes, string key = "", string input = "")
    {
        var planned = new List<(long Offset, byte[] Bytes)>();
        foreach (var (address, bytes) in writes)
        {
            if (Image.VaddrToOffset(address) is not { } fileOffset) return Result<HookRecord>.Fail($"0x{address:X} is not mapped in the file");
            long offset = (long)fileOffset;
            if (offset + bytes.Length > Image.Raw.Length) return Result<HookRecord>.Fail($"0x{address:X} is too close to the end of the file");
            if (Overlaps(offset, bytes.Length) || planned.Any(p => p.Offset < offset + bytes.Length && offset < p.Offset + p.Bytes.Length))
                return Result<HookRecord>.Fail($"0x{address:X} is already patched; remove the hook that changed it first");
            planned.Add((offset, bytes));
        }
        foreach (var (offset, bytes) in planned)
        {
            var applied = Patcher.Apply(Image, offset, bytes);
            if (!applied.IsOk) return Result<HookRecord>.Fail(applied.Error!);
            Project.SetPatch(applied.Value!);
        }
        RefreshXRefs();
        var hooks = Hooks();
        var record = new HookRecord(NextHookId(hooks), kind, name, detail, target, planned.Select(p => p.Offset).ToArray(), key, input);
        hooks.Add(record);
        SaveHooks(hooks);
        return Result<HookRecord>.Ok(record);
    }

    public Result<HookRecord> AddCustomHook(ulong method, string name, string text, string key = "", bool replace = false) =>
        AddCaveHook(HookKind.Custom, method, name, text, replace ? "edited code in new space" : "custom asm", key, text, replace);

    public Result<HookRecord> AddGeneratedHook(HookKind kind, ulong method, string name, string text, string detail, string key, string input) =>
        AddCaveHook(kind, method, name, text, detail, key, input, false);

    private Result<HookRecord> AddCaveHook(HookKind kind, ulong method, string name, string text, string detail, string key, string input, bool replace)
    {
        if (Image.ReadAt(method, HookCave.EntrySize) is not { Length: HookCave.EntrySize } original) return Result<HookRecord>.Fail($"0x{method:X} is not mapped in the file");
        var customs = CustomHooks();
        int slot = HookCave.FreeSlot(customs.Select(h => (h.Slot, 1)).Concat(Scripts().Select(script => (script.Slot, ScriptBlock.Slots))), 1);
        var hook = new CustomHook(slot, method, name, text, original.ToArray(), replace);
        var built = HookCave.Build(Image, hook);
        if (!built.IsOk) return Result<HookRecord>.Fail(built.Error!);
        var applied = ApplyHook(kind, name, detail, method, new[] { (method, built.Value!.Entry) }, key, input);
        if (!applied.IsOk) return applied;
        customs.Add(hook);
        SaveCustomHooks(customs);
        return applied;
    }

    private const string MetaScripts = "scripts";

    public List<ScriptRecord> Scripts()
    {
        var json = Project.GetMeta(MetaScripts);
        if (string.IsNullOrEmpty(json)) return new();
        try { return System.Text.Json.JsonSerializer.Deserialize<List<ScriptRecord>>(json) ?? new(); }
        catch (System.Text.Json.JsonException) { return new(); }
    }

    private void SaveScripts(List<ScriptRecord> scripts)
    {
        _revision++;
        Project.SetMeta(MetaScripts, System.Text.Json.JsonSerializer.Serialize(scripts));
    }

    internal sealed record ScriptPlan(CompiledScript Script, ulong Method, HookMode Mode);

    internal sealed record ScriptRequest(string Name, string Key, ulong Target, string Source, HookMode Mode, bool Class = false, string? Input = null);

    private sealed record ScriptState(int Revision, List<HookRecord> Hooks, List<ScriptRecord> Scripts, List<CustomHook> Customs);

    public sealed class ScriptDraft
    {
        internal int Revision { get; init; }
        internal IReadOnlyList<ScriptRequest> Requests { get; init; } = Array.Empty<ScriptRequest>();
        internal IReadOnlyList<ScriptPlan> Plans { get; init; } = Array.Empty<ScriptPlan>();
        internal IReadOnlyList<int> Slots { get; init; } = Array.Empty<int>();
        internal IReadOnlyList<HookRecord> Replaced { get; init; } = Array.Empty<HookRecord>();
        internal (string Name, string Key, string Source)? NewClass { get; init; }
    }

    private ScriptState ReadScriptState() => new(_revision, Hooks(), Scripts(), CustomHooks());

    public const string ClassDetail = "class method";

    public static bool IsClassScript(HookRecord hook) => hook.Kind == HookKind.CSharp && hook.Detail.StartsWith(ClassDetail, StringComparison.Ordinal);

    private static readonly byte[] ScriptSpace = new byte[ScriptBlock.Size];

    private ulong ScriptDataStart(IReadOnlyList<CustomHook> customs, IReadOnlyList<int> scriptSlots) =>
        HookCave.DataAddress(Image, customs, scriptSlots.Select(slot => (slot, ScriptSpace)).ToList());

    private static ulong ScriptRegion(ulong start, int slot) => start + (ulong)slot * (ulong)ScriptBlock.DataSlotBytes;

    public Result<string> CheckScript(ulong target, string source)
    {
        var customs = CustomHooks();
        var plan = PlanScript(target, source, HookMode.Replace, ScriptRegion(ScriptDataStart(customs, Scripts().Select(script => script.Slot).ToList()), 0));
        if (!plan.IsOk) return Result<string>.Fail(plan.Error!);
        if (Image.ReadAt(target, HookCave.EntrySize) is not { Length: HookCave.EntrySize } original) return Result<string>.Fail($"0x{target:X} is not mapped in the file");
        var built = BuildScriptBlock(0, plan.Value!, original.ToArray());
        return built.IsOk ? Result<string>.Ok("ready to hook") : Result<string>.Fail(built.Error!);
    }

    public Result<HookRecord> ApplyScript(string name, string key, ulong target, string source, HookMode mode = HookMode.Replace)
    {
        var draft = DraftScript(name, key, target, source, mode)();
        if (!draft.IsOk) return Result<HookRecord>.Fail(draft.Error!);
        var applied = ApplyDraft(draft.Value!);
        return applied.IsOk ? Result<HookRecord>.Ok(applied.Value![0]) : Result<HookRecord>.Fail(applied.Error!);
    }

    public Result<List<HookRecord>> ApplyClassScript(string name, string source, string recovered)
    {
        var draft = DraftClassScript(source, recovered)();
        return draft.IsOk ? ApplyDraft(draft.Value!) : Result<List<HookRecord>>.Fail(draft.Error!);
    }

    public Func<Result<ScriptDraft>> DraftScript(string name, string key, ulong target, string source, HookMode mode = HookMode.Replace)
    {
        if (target == 0) return DraftNewClass(name, source);
        var state = ReadScriptState();
        return () => DraftRequests(state, [new ScriptRequest(name, key, target, source, mode)], new HashSet<string>(StringComparer.Ordinal));
    }

    public Func<Result<ScriptDraft>> DraftClassScript(string source, string recovered)
    {
        var state = ReadScriptState();
        return () => DraftClass(state, source, recovered);
    }

    private Result<ScriptDraft> DraftClass(ScriptState state, string source, string recovered)
    {
        if (Il2Cpp is not { } program) return Result<ScriptDraft>.Fail("no il2cpp metadata loaded");
        string reduced = Squeeze(ScriptChanges.Reduce(source, recovered));
        var compiled = ScriptCompiler.Compile(program, Image, reduced);
        if (!compiled.IsOk) return Result<ScriptDraft>.Fail(compiled.Error!);
        if (compiled.Value!.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) is { } error) return Result<ScriptDraft>.Fail(error.Message);
        var unchanged = ScriptChanges.Methods(program, source, recovered).Unchanged;
        var keys = new HookKeys(program);
        var requests = new List<ScriptRequest>();
        foreach (int index in compiled.Value.Methods.Select(method => method.Target).OfType<ExistingMethodTarget>().Select(target => target.MethodIndex).Distinct())
        {
            var method = program.Methods[index];
            string owner = program.Types[method.TypeIndex].Name;
            requests.Add(new ScriptRequest($"{owner}.{method.Name}", keys.Method(method), method.Address, reduced, HookMode.Replace, true, source));
        }
        if (requests.Count == 0 && unchanged.Count == 0) return Result<ScriptDraft>.Fail("no method changed from the recovered source");
        return DraftRequests(state, requests, RevertedClassHooks(state, program, unchanged));
    }

    private static string Squeeze(string text)
    {
        var lines = new List<string>();
        foreach (string line in text.Split('\n'))
            if (!string.IsNullOrWhiteSpace(line)) lines.Add(line.TrimEnd('\r'));
            else if (lines.Count > 0 && lines[^1].Length > 0) lines.Add("");
        return string.Join("\n", lines);
    }

    private static HashSet<string> RevertedClassHooks(ScriptState state, Il2CppProgram program, IReadOnlySet<int> unchanged) =>
        state.Hooks.Where(hook => IsClassScript(hook) && program.MethodByAddress.TryGetValue(hook.Target, out int index) && unchanged.Contains(index))
            .Select(hook => hook.Key).ToHashSet(StringComparer.Ordinal);

    private Result<ScriptDraft> DraftRequests(ScriptState state, IReadOnlyList<ScriptRequest> requests, IReadOnlySet<string> reverted)
    {
        var keys = requests.Select(request => request.Key).Concat(reverted).ToHashSet(StringComparer.Ordinal);
        var replaced = state.Hooks.Where(hook => hook.Kind == HookKind.CSharp && keys.Contains(hook.Key)).ToList();
        var replacedIds = replaced.Select(hook => hook.Id).ToHashSet();
        var kept = state.Scripts.Where(script => !replacedIds.Contains(script.HookId)).ToList();
        var taken = state.Customs.Select(custom => (custom.Slot, 1)).Concat(kept.Select(script => (script.Slot, ScriptBlock.Slots))).ToList();
        var slots = new int[requests.Count];
        for (int i = 0; i < requests.Count; i++)
        {
            slots[i] = HookCave.FreeSlot(taken, ScriptBlock.Slots);
            taken.Add((slots[i], ScriptBlock.Slots));
        }
        ulong start = ScriptDataStart(state.Customs, kept.Select(script => script.Slot).Concat(slots).ToList());
        var plans = new ScriptPlan[requests.Count];
        for (int i = 0; i < requests.Count; i++)
        {
            var plan = PlanScript(requests[i].Target, requests[i].Source, requests[i].Mode, ScriptRegion(start, slots[i]));
            if (!plan.IsOk) return Result<ScriptDraft>.Fail(plan.Error!);
            plans[i] = plan.Value!;
        }
        return Result<ScriptDraft>.Ok(new ScriptDraft { Revision = state.Revision, Requests = requests, Plans = plans, Slots = slots, Replaced = replaced });
    }

    public Result<List<HookRecord>> ApplyDraft(ScriptDraft draft)
    {
        if (draft.Revision != _revision) return Result<List<HookRecord>>.Fail("the hooks changed while the script compiled, apply it again");
        if (draft.NewClass is { } added) return ApplyNewClass(added.Name, added.Key, added.Source);
        using var batch = BeginHookBatch();
        foreach (var hook in draft.Replaced) RemoveHook(hook.Id);
        var records = new List<HookRecord>();
        for (int i = 0; i < draft.Requests.Count; i++)
        {
            var request = draft.Requests[i];
            var plan = draft.Plans[i];
            if (Image.ReadAt(request.Target, HookCave.EntrySize) is not { Length: HookCave.EntrySize } original) return Result<List<HookRecord>>.Fail($"0x{request.Target:X} is not mapped in the file");
            var built = BuildScriptBlock(draft.Slots[i], plan, original.ToArray());
            if (!built.IsOk) return Result<List<HookRecord>>.Fail(built.Error!);
            string detail = (request.Class ? ClassDetail + ", " : "") + $"{plan.Mode.ToString().ToLowerInvariant()}, {plan.Script.Methods.Count} method(s)";
            var applied = ApplyHook(HookKind.CSharp, request.Name, detail, request.Target, new[] { (request.Target, built.Value!.Entry) }, request.Key, request.Input ?? request.Source);
            if (!applied.IsOk) return Result<List<HookRecord>>.Fail(applied.Error!);
            var scripts = Scripts();
            scripts.Add(new ScriptRecord(applied.Value!.Id, draft.Slots[i], request.Target, request.Name, request.Source, plan.Mode, original.ToArray()));
            SaveScripts(scripts);
            records.Add(applied.Value);
        }
        return Result<List<HookRecord>>.Ok(records);
    }

    private Result<ScriptPlan> PlanScript(ulong target, string source, HookMode mode, ulong region)
    {
        if (Il2Cpp is not { } program) return Result<ScriptPlan>.Fail("no il2cpp metadata loaded");
        if (!program.MethodByAddress.TryGetValue(target, out int methodIndex)) return Result<ScriptPlan>.Fail($"0x{target:X} is not a method of this build");
        var compiled = ScriptCompiler.Compile(program, Image, source, new ScriptCompileOptions { Bind = new BindOptions(methodIndex, mode), DataBase = region });
        if (!compiled.IsOk) return Result<ScriptPlan>.Fail(compiled.Error!);
        var script = compiled.Value!;
        if (script.Diagnostics.FirstOrDefault(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error) is { } error) return Result<ScriptPlan>.Fail(error.Message);
        var modes = script.Methods.Select(method => method.Target is ExistingMethodTarget { MethodIndex: var index } && index == methodIndex ? (HookMode?)mode : null).ToList();
        if (modes.All(hookMode => hookMode is null)) return Result<ScriptPlan>.Fail($"the script does not change the method at 0x{target:X}");
        var method = program.Methods[methodIndex];
        if (Image.FunctionAt(target) is { } function && function.Addr == target && function.Size > 0 && function.Size < (ulong)HookCave.EntrySize)
            return Result<ScriptPlan>.Fail($"{method.Name} is too short for a hook ({HookCave.EntrySize} bytes needed)");
        return Result<ScriptPlan>.Ok(new ScriptPlan(new CompiledScript(script.Methods, script.Diagnostics, source, modes) { Data = script.Data }, target, mode));
    }

    private Result<ScriptBuild> BuildScriptBlock(int slot, ScriptPlan plan, byte[] original)
    {
        var codes = plan.Script.Methods.Select(method => new ScriptCode(method.Words, method.Fixups)).ToList();
        return ScriptBlock.Build(Image, slot, plan.Method, original, codes, plan.Script.Modes);
    }

    private Func<Result<ScriptDraft>> DraftNewClass(string name, string source)
    {
        var key = ScriptNewClass.KeyOf(source);
        if (!key.IsOk) return () => Result<ScriptDraft>.Fail(key.Error!);
        int revision = _revision;
        var build = BuildLibrary(key.Value!, source);
        return () => build() is { IsOk: false } failed
            ? Result<ScriptDraft>.Fail(failed.Error!)
            : Result<ScriptDraft>.Ok(new ScriptDraft { Revision = revision, NewClass = (name, key.Value!, source) });
    }

    private Result<List<HookRecord>> ApplyNewClass(string name, string key, string source)
    {
        using var batch = BeginHookBatch();
        foreach (var existing in Hooks().Where(hook => hook.Kind == HookKind.CSharp && hook.Key == key).ToList()) RemoveHook(existing.Id);
        var applied = ApplyHook(HookKind.CSharp, name, "new class", 0, Array.Empty<(ulong, byte[])>(), key, source);
        return applied.IsOk ? Result<List<HookRecord>>.Ok([applied.Value!]) : Result<List<HookRecord>>.Fail(applied.Error!);
    }

    public Result<HookRecord> ReplaceLiteral(int index, string text)
    {
        if (Il2Cpp is not { } program) return Result<HookRecord>.Fail("no il2cpp metadata loaded");
        if (index < 0 || index >= program.Meta.StringLiterals.Length) return Result<HookRecord>.Fail($"string literal #{index} does not exist");
        var hooks = Hooks();
        hooks.RemoveAll(hook => hook.Kind == HookKind.Literal && hook.Target == (ulong)index);
        string original = program.Meta.OriginalStringLiteral(index);
        if (text == original)
        {
            SetLiteral(index, null);
            SaveHooks(hooks);
            return Result<HookRecord>.Fail("the text is the same as the original, so the replacement was removed");
        }
        SetLiteral(index, text);
        var record = new HookRecord(NextHookId(hooks), HookKind.Literal, $"string #{index}", text, (ulong)index, Array.Empty<long>(), original, text);
        hooks.Add(record);
        SaveHooks(hooks);
        return Result<HookRecord>.Ok(record);
    }

    public Result<bool> RemoveHook(int id)
    {
        var hooks = Hooks();
        if (hooks.FirstOrDefault(hook => hook.Id == id) is not { } hook) return Result<bool>.Fail("that hook is already removed");
        if (hook.Kind == HookKind.Literal) SetLiteral((int)hook.Target, null);
        if (hook.Kind.UsesCave() && hook.Kind != HookKind.CSharp) SaveCustomHooks(CustomHooks().Where(custom => custom.Method != hook.Target).ToList());
        if (hook.Kind == HookKind.CSharp) SaveScripts(Scripts().Where(script => script.HookId != hook.Id).ToList());
        foreach (long offset in hook.Offsets) RevertAt(offset);
        if (hook.Offsets.Length > 0) RefreshXRefs();
        hooks.Remove(hook);
        SaveHooks(hooks);
        return Result<bool>.Ok(true);
    }

    public Result<bool> SetHookEnabled(int id, bool enabled)
    {
        var hooks = Hooks();
        int index = hooks.FindIndex(hook => hook.Id == id);
        if (index < 0) return Result<bool>.Fail("that hook is already removed");
        var hook = hooks[index];
        if (hook.Disabled != enabled) return Result<bool>.Ok(true);
        if (enabled)
        {
            var saved = hook.Saved ?? Array.Empty<byte[]>();
            if (saved.Length != hook.Offsets.Length) return Result<bool>.Fail("the hook's saved bytes are missing; remove it and add it again");
            for (int i = 0; i < saved.Length; i++)
                if (Overlaps(hook.Offsets[i], saved[i].Length)) return Result<bool>.Fail($"file offset 0x{hook.Offsets[i]:X} is patched by another hook now; remove that one first");
            for (int i = 0; i < saved.Length; i++)
            {
                var applied = Patcher.Apply(Image, hook.Offsets[i], saved[i]);
                if (!applied.IsOk) return Result<bool>.Fail(applied.Error!);
                Project.SetPatch(applied.Value!);
            }
            if (hook.Kind == HookKind.Literal) SetLiteral((int)hook.Target, hook.Detail);
            hooks[index] = hook with { Disabled = false, Saved = null };
        }
        else
        {
            var saved = hook.Offsets.Select(offset => Image.Patches.FirstOrDefault(patch => patch.Offset == offset)?.Replacement ?? Array.Empty<byte>()).ToArray();
            foreach (long offset in hook.Offsets) RevertAt(offset);
            if (hook.Kind == HookKind.Literal) SetLiteral((int)hook.Target, null);
            hooks[index] = hook with { Disabled = true, Saved = saved };
        }
        if (hook.Offsets.Length > 0) RefreshXRefs();
        SaveHooks(hooks);
        return Result<bool>.Ok(true);
    }

    public Result<bool> ExportPatched(string path)
    {
        var patched = PatchedLibrary();
        if (!patched.IsOk) return Result<bool>.Fail(patched.Error!);
        return WriteExport(path, stream => stream.Write(patched.Value!));
    }

    private const ulong TransactionCode = 0x400000;

    private sealed record LibraryBuild(byte[] Library, byte[]? Metadata, bool NewClasses);

    private static bool IsNewClassHook(HookRecord hook) => hook.Kind == HookKind.CSharp && hook.Key.StartsWith(ScriptNewClass.KeyPrefix, StringComparison.Ordinal);

    private Func<Result<LibraryBuild>> BuildLibrary(string? replacedKey, string? extraSource)
    {
        var off = Hooks().Where(hook => hook.Kind.UsesCave() && hook.Disabled).Select(hook => hook.Target).ToHashSet();
        var customs = CustomHooks().Where(custom => !off.Contains(custom.Method)).ToList();
        var scripts = Scripts().Where(script => !off.Contains(script.Method)).ToList();
        var classes = Hooks().Where(hook => IsNewClassHook(hook) && !hook.Disabled && hook.Key != replacedKey).Select(hook => hook.Input).ToList();
        if (extraSource is not null) classes.Add(extraSource);
        byte[] raw = (byte[])Image.Raw.Clone();
        if (customs.Count == 0 && scripts.Count == 0 && classes.Count == 0) return () => Result<LibraryBuild>.Ok(new LibraryBuild(raw, null, false));
        var edits = LiteralEdits();
        return () => BuildLibrary(raw, customs, scripts, classes, edits);
    }

    private Result<LibraryBuild> BuildLibrary(byte[] raw, List<CustomHook> customs, List<ScriptRecord> scripts, List<string> classes, Dictionary<int, string> edits)
    {
        if (Il2Cpp is not { } program) return Result<LibraryBuild>.Fail("no il2cpp metadata loaded");

        var transaction = new ElfTransaction(raw, TransactionCode);
        ulong caveBase = HookCave.Base(Image);
        int units = HookCave.Units(customs, scripts.Select(script => (script.Slot, ScriptSpace)).ToList());
        var cave = transaction.ReserveCode(HookCave.SlotAddress(Image, 0) - caveBase + (ulong)units * HookCave.SlotSize);
        if (!cave.IsOk) return Result<LibraryBuild>.Fail(cave.Error!);
        if (cave.Value != caveBase) return Result<LibraryBuild>.Fail("the library layout does not match the hook cave");

        var blocks = new List<(int Slot, byte[] Code)>();
        foreach (var script in scripts)
        {
            var region = transaction.AddData(ScriptBlock.DataRegion, 8);
            if (!region.IsOk) return Result<LibraryBuild>.Fail(region.Error!);
            var plan = PlanScript(script.Method, script.Source, script.Mode, region.Value!);
            if (!plan.IsOk) return Result<LibraryBuild>.Fail($"{script.Name}: {plan.Error}");
            var built = BuildScriptBlock(script.Slot, plan.Value!, script.Original);
            if (!built.IsOk) return Result<LibraryBuild>.Fail($"{script.Name}: {built.Error}");
            blocks.Add((script.Slot, built.Value!.Block));
            if (plan.Value!.Script.Data.Length > 0) transaction.Write(region.Value!, plan.Value.Script.Data);
        }
        var segment = HookCave.Slots(Image, customs, blocks);
        if (!segment.IsOk) return Result<LibraryBuild>.Fail(segment.Error!);
        transaction.Write(caveBase, segment.Value!);

        byte[]? metadata = null;
        if (classes.Count > 0)
        {
            if (MetadataBytes is null) return Result<LibraryBuild>.Fail("no global-metadata.dat to register the classes in");
            var registered = ScriptClassBuilder.Register(transaction, Image, program, PatchedMetadataOrOriginal(edits), classes);
            if (!registered.IsOk) return Result<LibraryBuild>.Fail(registered.Error!);
            metadata = registered.Value!.Metadata;
        }
        var library = transaction.Commit();
        if (!library.IsOk) return Result<LibraryBuild>.Fail(library.Error!);
        return Result<LibraryBuild>.Ok(new LibraryBuild(library.Value!, metadata, classes.Count > 0));
    }

    private byte[] PatchedMetadataOrOriginal(Dictionary<int, string> edits)
    {
        if (edits.Count == 0) return MetadataBytes!;
        var patched = LiteralPatcher.Apply(MetadataBytes!, edits);
        return patched.IsOk ? patched.Value! : MetadataBytes!;
    }

    private Result<byte[]> PatchedLibrary()
    {
        var built = BuildLibrary(null, null)();
        if (!built.IsOk) return Result<byte[]>.Fail(built.Error!);
        return built.Value!.NewClasses ? Result<byte[]>.Fail("new classes are saved with Save to APK, which also writes their metadata") : Result<byte[]>.Ok(built.Value.Library);
    }

    public Result<ApkChanges> BuildApkChanges() => DraftApkChanges()();

    public Func<Result<ApkChanges>> DraftApkChanges()
    {
        if (ArchivePath is not { } archivePath) return () => Result<ApkChanges>.Fail("no apk is open");
        var build = BuildLibrary(null, null);
        var edits = LiteralEdits();
        return () => ApkChangesOf(archivePath, build(), edits);
    }

    private Result<ApkChanges> ApkChangesOf(string archivePath, Result<LibraryBuild> built, Dictionary<int, string> edits)
    {
        if (!built.IsOk) return Result<ApkChanges>.Fail(built.Error!);
        byte[]? metadata = built.Value!.Metadata;
        if (metadata is null && MetadataBytes is { } original && edits.Count > 0)
        {
            var patched = LiteralPatcher.Apply(original, edits);
            if (!patched.IsOk) return Result<ApkChanges>.Fail(patched.Error!);
            metadata = patched.Value;
        }
        string prefix = archivePath + "!/";
        string? entry = Image.Path.StartsWith(prefix, StringComparison.Ordinal) ? Image.Path[prefix.Length..] : null;
        var changes = new ApkChanges(built.Value.Library, metadata, null, entry);
        if (!built.Value.NewClasses) return Result<ApkChanges>.Ok(changes);
        var archive = ApkArchive.Open(archivePath);
        if (!archive.IsOk) return Result<ApkChanges>.Fail(archive.Error!);
        using var open = archive.Value!;
        var json = open.Read(ApkChanges.ScriptingAssembliesPath);
        if (!json.IsOk) return Result<ApkChanges>.Fail("the apk has no assets/bin/Data/ScriptingAssemblies.json");
        var listed = ScriptingAssemblies.AddAssembly(json.Value!, ScriptNewClass.ImageName);
        if (!listed.IsOk) return Result<ApkChanges>.Fail(listed.Error!);
        return Result<ApkChanges>.Ok(changes.Merge(ApkChanges.ScriptingAssemblies(listed.Value!)));
    }

    private Result<bool> WriteExport(string path, Action<Stream> write)
    {
        if (IsOpenFile(path)) return Result<bool>.Fail($"cannot write over {PathDisplay.Mask(path)}, which is open in cppspy");
        try { AtomicFile.Write(path, write); return Result<bool>.Ok(true); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Result<bool>.Fail($"failed to write {PathDisplay.Mask(path)}: {exception.Message}");
        }
    }

    private bool IsOpenFile(string path)
    {
        string full = Path.GetFullPath(path);
        return new[] { Image.Path, MetadataPath, Project.FilePath }
            .Any(open => open is { Length: > 0 } && !open.Contains("!/", StringComparison.Ordinal) && string.Equals(Path.GetFullPath(open), full, StringComparison.OrdinalIgnoreCase));
    }

    public Result<int> SaveHookPack(string path)
    {
        var scripts = Scripts();
        var entries = Hooks().Where(hook => hook.Key.Length > 0 && hook.Kind != HookKind.Code && !hook.Disabled)
            .Select(hook => new HookPackEntry(hook.Kind, hook.Key, hook.Name, PackInput(hook, scripts), IsClassScript(hook))).ToList();
        if (entries.Count == 0) return Result<int>.Fail("no hooks can be saved; edited code and hooks made before 0.8.5 are tied to this build");
        var options = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
        var written = WriteExport(path, stream => stream.Write(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(entries, options)));
        return written.IsOk ? Result<int>.Ok(entries.Count) : Result<int>.Fail(written.Error!);
    }

    private static string PackInput(HookRecord hook, IReadOnlyList<ScriptRecord> scripts) =>
        IsClassScript(hook) && scripts.FirstOrDefault(script => script.HookId == hook.Id) is { } script ? script.Source : hook.Input;

    public static Result<List<HookPackEntry>> LoadHookPack(string path)
    {
        try
        {
            var entries = System.Text.Json.JsonSerializer.Deserialize<List<HookPackEntry?>>(File.ReadAllText(path));
            if (entries is null || entries.Count == 0) return Result<List<HookPackEntry>>.Fail("the hook file is empty");
            var hooks = new List<HookPackEntry>(entries.Count);
            foreach (var entry in entries)
            {
                if (entry is null) return Result<List<HookPackEntry>>.Fail($"{Path.GetFileName(path)} has an entry that is not a hook");
                hooks.Add(entry with { Key = entry.Key ?? "", Name = entry.Name ?? "", Input = entry.Input ?? "" });
            }
            return Result<List<HookPackEntry>>.Ok(hooks);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {
            return Result<List<HookPackEntry>>.Fail($"cannot read {Path.GetFileName(path)}: {exception.Message}");
        }
    }

    public Result<List<string>> ExportHookedFiles(string folder)
    {
        var written = new List<string>();
        string library = Path.Combine(folder, Path.GetFileName(Image.Path.Split("!/")[^1]));
        var so = ExportPatched(library);
        if (!so.IsOk) return Result<List<string>>.Fail(so.Error!);
        written.Add(library);
        if (MetadataBytes is not null)
        {
            string metadata = Path.Combine(folder, "global-metadata.dat");
            var meta = ExportMetadata(metadata);
            if (!meta.IsOk) return Result<List<string>>.Fail(meta.Error!);
            written.Add(metadata);
        }
        return Result<List<string>>.Ok(written);
    }

    public Result<int> ExportFridaScript(string path)
    {
        ulong loadBase = Image.Segments.Where(segment => segment.Type == "LOAD").Select(segment => segment.Addr & ~0xFFFUL).DefaultIfEmpty(0UL).Min();
        var entries = new List<(string Name, string Kind, IReadOnlyList<(ulong Rva, byte[] Bytes)> Patches)>();
        var skipped = new List<(string Name, string Reason)>();
        foreach (var hook in Hooks())
        {
            if (hook.Kind is HookKind.Literal) { skipped.Add((hook.Name, "string literal, changed in global-metadata.dat")); continue; }
            if (hook.Kind.UsesCave()) { skipped.Add((hook.Name, "custom code, needs the exported library")); continue; }
            if (hook.Disabled) { skipped.Add((hook.Name, "turned off")); continue; }
            var patches = new List<(ulong Rva, byte[] Bytes)>();
            foreach (long offset in hook.Offsets)
                if (Image.Patches.FirstOrDefault(patch => patch.Offset == offset) is { } patch && Image.OffsetToVaddr((ulong)offset) is { } address)
                    patches.Add((address - loadBase, patch.Replacement));
            if (patches.Count > 0) entries.Add((hook.Name, hook.Kind.ToString().ToLowerInvariant(), patches));
            else skipped.Add((hook.Name, "no bytes to write"));
        }
        if (entries.Count == 0) return Result<int>.Fail("no hooks can be exported; string and custom asm hooks need the exported game files");
        string script = FridaScript.Build(Path.GetFileName(Image.Path.Split("!/")[^1]), entries, skipped);
        var written = WriteExport(path, stream => stream.Write(System.Text.Encoding.UTF8.GetBytes(script)));
        return written.IsOk ? Result<int>.Ok(entries.Count) : Result<int>.Fail(written.Error!);
    }

    public void RevertAllPatches()
    {
        foreach (var patch in Image.Patches.ToList())
        {
            Patcher.Revert(Image, patch);
            Project.RemovePatch(patch.Offset);
        }
        foreach (int index in LiteralEdits().Keys) SetLiteral(index, null);
        SaveCustomHooks(new());
        SaveScripts(new());
        SaveHooks(new());
        Image.XRefs = XRefBuilder.Refresh(Image);
    }

    public Result<bool> RevertPatch(long offset)
    {
        if (Image.Patches.FirstOrDefault(patch => patch.Offset == offset) is not { } patch) return Result<bool>.Fail("that patch is already reverted");
        if (LoadHooks().FirstOrDefault(hook => !hook.Disabled && hook.Offsets.Contains(offset)) is { } owner)
            return Result<bool>.Fail($"that patch belongs to the hook {owner.Name}; turn the hook off in the Hooks tab instead");
        var reverted = Patcher.Revert(Image, patch);
        if (!reverted.IsOk) return reverted;
        Project.RemovePatch(offset);
        Image.XRefs = XRefBuilder.Refresh(Image);
        return Result<bool>.Ok(true);
    }

    private void RevertAt(long offset)
    {
        if (Image.Patches.FirstOrDefault(patch => patch.Offset == offset) is not { } patch) return;
        Patcher.Revert(Image, patch);
        Project.RemovePatch(offset);
    }

    private bool Overlaps(long offset, int length) =>
        Image.Patches.Any(patch => patch.Offset < offset + length && offset < patch.Offset + patch.Replacement.Length);

    private int _batch;
    private bool _xrefsStale;

    public IDisposable BeginHookBatch()
    {
        _batch++;
        return new HookBatch(this);
    }

    private void RefreshXRefs()
    {
        if (_batch > 0) { _xrefsStale = true; return; }
        Image.XRefs = XRefBuilder.Refresh(Image);
    }

    private void EndHookBatch()
    {
        if (--_batch > 0 || !_xrefsStale) return;
        _xrefsStale = false;
        Image.XRefs = XRefBuilder.Refresh(Image);
    }

    private sealed class HookBatch(Workspace workspace) : IDisposable
    {
        private bool _done;

        public void Dispose()
        {
            if (_done) return;
            _done = true;
            workspace.EndHookBatch();
        }
    }

    private static int NextHookId(List<HookRecord> hooks) => hooks.Count == 0 ? 1 : hooks.Max(hook => hook.Id) + 1;

    private void AfterPatch(Patch patch)
    {
        Project.SetPatch(patch);
        Image.XRefs = XRefBuilder.Refresh(Image);
    }

    public void Dispose()
    {
        _search?.Dispose();
        Project.Dispose();
    }
}
