using System.Buffers.Binary;
using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptBlockTests
{
    private const uint Nop = 0xD503201F;
    private const uint Ret = 0xD65F03C0;
    private const ulong Method = 0x1000;
    private const ulong Block = 0x11000;
    private const ulong Code = 0x11100;

    private static BinaryImage Image() => new()
    {
        Path = "libil2cpp.so",
        Sections = Array.Empty<Section>(),
        Segments = new[] { new Segment("LOAD", 0x1000, 0, 64, 64, "RX") },
        Imports = Array.Empty<Symbol>(),
        Exports = Array.Empty<Symbol>(),
        Raw = new byte[64],
    };

    private static byte[] Original() => Bytes(Nop, Nop, Nop, Nop);

    private static byte[] Bytes(params uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
        return bytes;
    }

    private static uint Word(byte[] bytes, ulong address) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)(address - Block)));

    private static Result<ScriptBuild> Build(IReadOnlyList<ScriptCode> methods, params HookMode?[] modes) =>
        ScriptBlock.Build(Image(), 0, Method, Original(), methods, modes);

    private static ScriptCode Code1(uint[] words, params Fixup[] fixups) => new(words, fixups);

    [Fact]
    public void ReplaceRunsTheBodyFromTheCodeOffsetAndTheEntryJumpsThere()
    {
        var built = Build([Code1([Ret])], HookMode.Replace);
        Assert.True(built.IsOk, built.Error);
        Assert.Equal(new uint[] { 0x58000051, 0xD61F0220, (uint)Code, (uint)(Code >> 32) }, Words(built.Value!.Entry));
        Assert.Equal(Ret, Word(built.Value.Block, Code));
        Assert.Equal(ScriptBlock.Size, (ulong)built.Value.Block.Length);
    }

    [Fact]
    public void TheTrampolineHoldsTheRelocatedOriginal()
    {
        var built = Build([Code1([Ret])], HookMode.Replace);
        Assert.True(built.IsOk, built.Error);
        Assert.Equal(Nop, Word(built.Value!.Block, Block));
    }

    [Fact]
    public void CallOriginalBecomesACallToTheTrampoline()
    {
        var built = Build([Code1([0x94000000], new Fixup(0, FixupKind.CallOriginal, 0))], HookMode.Replace);
        Assert.True(built.IsOk, built.Error);
        Assert.Equal(0x97FFFFC0u, Word(built.Value!.Block, Code));
    }

    [Fact]
    public void CallToAnotherMethodOfTheScriptGoesToItsStart()
    {
        var body = Code1([0x94000000], new Fixup(0, FixupKind.CallScript, 1));
        var helper = Code1([Ret]);
        var built = Build([body, helper], HookMode.Replace, null);
        Assert.True(built.IsOk, built.Error);
        Assert.Equal(0x94000004u, Word(built.Value!.Block, Code));
        Assert.Equal(Ret, Word(built.Value.Block, Code + 0x10));
    }

    [Fact]
    public void CallToANearAddressIsADirectBranch()
    {
        var built = Build([Code1([0x94000000], new Fixup(0, FixupKind.Call, 0x20000))], HookMode.Replace);
        Assert.True(built.IsOk, built.Error);
        Assert.Equal(0x94003BC0u, Word(built.Value!.Block, Code));
        Assert.Equal(0u, Word(built.Value.Block, Code + 0x10));
    }

    [Fact]
    public void CallToAFarAddressGoesThroughAVeneerAfterTheCode()
    {
        var built = Build([Code1([0x94000000], new Fixup(0, FixupKind.Call, 0x90000000))], HookMode.Replace);
        Assert.True(built.IsOk, built.Error);
        Assert.Equal(0x94000004u, Word(built.Value!.Block, Code));
        Assert.Equal(new uint[] { 0x58000051, 0xD61F0220, 0x90000000, 0 }, Words(built.Value.Block[0x110..0x120]));
    }

    [Fact]
    public void TwoCallsToTheSameFarAddressShareOneVeneer()
    {
        var built = Build([Code1([0x94000000, 0x94000000], new Fixup(0, FixupKind.Call, 0x90000000), new Fixup(1, FixupKind.Call, 0x90000000))], HookMode.Replace);
        Assert.True(built.IsOk, built.Error);
        Assert.Equal(0x94000004u, Word(built.Value!.Block, Code));
        Assert.Equal(0x94000003u, Word(built.Value.Block, Code + 4));
        Assert.Equal(0u, Word(built.Value.Block, Code + 0x20));
    }

    [Fact]
    public void PageAddressIsPatchedToTheTargetPage()
    {
        var built = Build([Code1([0x90000000], new Fixup(0, FixupKind.PageAddress, 0x13000))], HookMode.Replace);
        Assert.True(built.IsOk, built.Error);
        Assert.Equal(0xD0000000u, Word(built.Value!.Block, Code));
    }

    [Fact]
    public void PrefixRunsTheBodyThenTailCallsTheOriginal()
    {
        var built = Build([Code1([Ret])], HookMode.Prefix);
        Assert.True(built.IsOk, built.Error);
        var block = built.Value!.Block;
        Assert.Equal(0xD10503FFu, Word(block, Code));
        ulong body = Code + 0x60;
        Assert.Equal(new uint[] { 0x58000051, 0xD61F0220, (uint)Code, (uint)(Code >> 32) }, Words(built.Value.Entry));
        Assert.Equal(Ret, Word(block, body));
        Assert.True(A64.IsBl(Word(block, Code + 44)));
        Assert.Equal(body, A64.BranchTarget(Code + 44, Word(block, Code + 44))!.Value);
        Assert.True(A64.IsB(Word(block, body - 4)));
        Assert.Equal(Block, A64.BranchTarget(body - 4, Word(block, body - 4))!.Value);
    }

    [Fact]
    public void PostfixRunsTheOriginalThenTheBodyThenReturns()
    {
        var built = Build([Code1([Ret])], HookMode.Postfix);
        Assert.True(built.IsOk, built.Error);
        var block = built.Value!.Block;
        ulong body = Code + 0x90;
        Assert.True(A64.IsBl(Word(block, Code + 44)));
        Assert.Equal(Block, A64.BranchTarget(Code + 44, Word(block, Code + 44))!.Value);
        Assert.True(A64.IsBl(Word(block, Code + 100)));
        Assert.Equal(body, A64.BranchTarget(Code + 100, Word(block, Code + 100))!.Value);
        Assert.Equal(Ret, Word(block, Code + 128));
        Assert.Equal(Ret, Word(block, body));
    }

    [Fact]
    public void RefusesAScriptWithTwoHooks() =>
        Assert.Equal("the script changes more than one method", Build([Code1([Ret]), Code1([Ret])], HookMode.Replace, HookMode.Prefix).Error);

    [Fact]
    public void RefusesAScriptWithoutAHook() =>
        Assert.Equal("the script has no hook method", Build([Code1([Ret])], (HookMode?)null).Error);

    [Fact]
    public void RefusesBodyTooLargeForTheBlock()
    {
        var words = new uint[(int)(ScriptBlock.Size / 4)];
        Array.Fill(words, Nop);
        var built = Build([Code1(words)], HookMode.Replace);
        Assert.False(built.IsOk);
        Assert.StartsWith("script is too large", built.Error);
    }

    [Fact]
    public void RefusesAMismatchedModeList() =>
        Assert.Equal("script methods and their modes do not match", Build([Code1([Ret])], HookMode.Replace, null).Error);

    private static uint[] Words(byte[] bytes)
    {
        var words = new uint[bytes.Length / 4];
        for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4));
        return words;
    }
}
