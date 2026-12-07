using CppSpy.Core.Arch;

namespace CppSpy.Core.Analysis;

public static class Analyzer
{
    public static void Run(BinaryImage image, IDemangler? demangler = null, CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        foreach (var warning in image.LoadWarnings) progress?.Report(warning);
        bool arm64 = ArchGate.IsArm64(image);
        progress?.Report("finding functions");
        image.Functions = arm64 ? FunctionFinder.Find(image) : new List<Function>();
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report($"scanning strings ({image.Functions.Count:N0} functions found)");
        image.Strings = StringScanner.Scan(image);
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report("demangling names");
        SymbolNaming.ApplyDemangling(image, demangler);
        progress?.Report("building cross-references");
        if (arm64)
        {
            image.XRefs = XRefBuilder.Build(image, cancellationToken);
            image.JniEntries = JniDetector.Detect(image);
        }
    }

    public static Result<BinaryImage> LoadAndAnalyze(string path, IDemangler? demangler = null, CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        progress?.Report($"reading {Path.GetFileName(path)}");
        var loaded = ElfLoader.Load(path);
        if (loaded.IsOk) Run(loaded.Value!, demangler, cancellationToken, progress);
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
