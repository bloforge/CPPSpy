using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class Analyzer
{
    public static void Run(BinaryImage image, IDemangler? demangler = null, CancellationToken cancellationToken = default, IProgress<string>? progress = null, bool buildXRefs = true)
    {
        foreach (var warning in image.LoadWarnings) progress?.Report(warning);
        bool arm64 = ArchGate.IsArm64(image);
        progress?.Report("finding functions and strings");
        var functions = new List<Function>();
        var strings = new List<DetectedString>();
        Parallel.Invoke(
            () => { if (arm64) functions = FunctionFinder.Find(image); },
            () => strings = StringScanner.Scan(image));
        image.Functions = functions;
        image.Strings = strings;
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report("demangling names");
        SymbolNaming.ApplyDemangling(image, demangler);
        if (!arm64) return;
        image.JniEntries = JniDetector.Detect(image);
        if (buildXRefs) BuildXRefs(image, cancellationToken, progress);
    }

    public static void BuildXRefs(BinaryImage image, CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        if (!ArchGate.IsArm64(image)) return;
        progress?.Report("building cross-references");
        image.XRefs = XRefBuilder.Build(image, cancellationToken);
    }

    public static Result<BinaryImage> LoadAndAnalyze(string path, IDemangler? demangler = null, CancellationToken cancellationToken = default, IProgress<string>? progress = null, bool buildXRefs = true)
    {
        progress?.Report($"reading {Path.GetFileName(path)}");
        var loaded = ElfLoader.Load(path);
        if (loaded.IsOk) Run(loaded.Value!, demangler, cancellationToken, progress, buildXRefs);
        return loaded;
    }

    public static Result<Function> Prepare(BinaryImage image, Function function)
    {
        if (ArchGate.Refusal(image, "disassembly") is { } refusal) return Result<Function>.Fail(refusal);
        var disassembly = Arm64Disassembler.Disassemble(image, function);
        if (!disassembly.IsOk) return Result<Function>.Fail(disassembly.Error!);
        if (function.BasicBlocks.Count == 0)
        {
            JumpTableResolver.Resolve(image, function);
            BasicBlockBuilder.Build(function);
        }
        return Result<Function>.Ok(function);
    }
}
