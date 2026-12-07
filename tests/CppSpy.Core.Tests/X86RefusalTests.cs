using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;
using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class X86RefusalTests
{
    private static BinaryImage X86Image() => ElfLoader.Load(ElfMachineTests.MakeElf(62, 8), "lib.so").Value!;

    private static Function AnyFunction() => new() { Addr = 0x1000, Name = "f", Size = 16 };

    [Fact]
    public void LoweringIsRefused()
    {
        var lowered = DecompilerPipeline.Lower(X86Image(), 0x1000, 16);
        Assert.False(lowered.IsOk);
        Assert.Equal("decompilation needs arm64-v8a code, and this library is x86_64", lowered.Error);
    }

    [Fact]
    public void DisassemblyIsRefused()
    {
        var range = Arm64Disassembler.DisassembleRange(X86Image(), 0x1000, 16);
        Assert.False(range.IsOk);
        Assert.Equal("disassembly needs arm64-v8a code, and this library is x86_64", range.Error);
    }

    [Fact]
    public void AnalysisFindsNoFunctionsOrCrossReferencesOnX86()
    {
        var image = X86Image();
        Analyzer.Run(image);
        Assert.Empty(image.Functions);
        Assert.Empty(image.JniEntries);
    }

    [Fact]
    public void PrepareIsRefused()
    {
        var prepared = Analyzer.Prepare(X86Image(), AnyFunction());
        Assert.False(prepared.IsOk);
        Assert.Contains("needs arm64-v8a code", prepared.Error);
    }

    [Fact]
    public void InstructionSearchThrowsInsteadOfReturningNothing()
    {
        var error = Assert.Throws<NotSupportedException>(() => InstructionSearch.Find(X86Image(), "ret"));
        Assert.Equal("instruction search needs arm64-v8a code, and this library is x86_64", error.Message);
    }

    [Fact]
    public void PseudoCTextIsARefusal()
    {
        Assert.Equal("pseudocode needs arm64-v8a code, and this library is x86_64", PseudoC.Generate(X86Image(), AnyFunction()));
    }

    [Fact]
    public void PseudoCDumpThrows()
    {
        Assert.Throws<NotSupportedException>(() => PseudoCDump.Targets(X86Image()));
    }

    [Fact]
    public void CallGraphThrows()
    {
        Assert.Throws<NotSupportedException>(() => CallGraphBuilder.Build(X86Image(), AnyFunction()));
    }

    [Fact]
    public void JumpTablesAreNotResolvedOnX86()
    {
        var image = X86Image();
        var function = AnyFunction();
        function.JumpTables[0x2000] = new ulong[] { 1 };
        JumpTableResolver.Resolve(image, function);
        Assert.Single(function.JumpTables);
    }
}
