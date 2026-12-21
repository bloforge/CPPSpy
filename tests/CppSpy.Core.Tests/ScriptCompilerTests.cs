using System.Buffers.Binary;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Emit;
using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptCompilerTests
{
    private const uint Nop = 0xD503201F;
    private const string PlayerTick = "namespace Game; public partial class Player { void Tick() { } }";

    private static readonly byte[] Original = Bytes(Nop, Nop, Nop, Nop);

    private static (Il2CppProgram Program, int Tick) Program()
    {
        var fixture = new BindingFixture();
        int tick = fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        return (fixture.Build(), tick);
    }

    private static ScriptCompileOptions Mode(int method, HookMode mode) => new() { Bind = new BindOptions(method, mode) };

    private static byte[] Bytes(params uint[] words)
    {
        var bytes = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(i * 4), words[i]);
        return bytes;
    }

    private static uint[] Words(byte[] bytes)
    {
        var words = new uint[bytes.Length / 4];
        for (int i = 0; i < words.Length; i++) words[i] = BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i * 4));
        return words;
    }

    private static ulong BranchTarget(uint word, ulong site) => site + (ulong)((long)((int)(word << 6) >> 6) * 4);

    private static ScriptBuild Place(CompiledScript script, Il2CppProgram program, ulong target)
    {
        var codes = script.Methods.Select(method => new ScriptCode(method.Words, method.Fixups)).ToList();
        var built = ScriptBlock.Build(program.Image, 0, target, Original, codes, script.Modes);
        Assert.True(built.IsOk, built.Error);
        return built.Value!;
    }

    [Fact]
    public void ReplaceHookCompilesToOneMethodOnTheHookedMethod()
    {
        var (program, tick) = Program();

        var compiled = ScriptCompiler.Compile(program, program.Image, PlayerTick, Mode(tick, HookMode.Replace));

        Assert.True(compiled.IsOk, compiled.Error);
        Assert.False(compiled.Value!.HasErrors, string.Join("; ", compiled.Value.Diagnostics.Select(d => d.Message)));
        Assert.Single(compiled.Value.Methods);
        Assert.Equal(HookMode.Replace, Assert.Single(compiled.Value.Modes, mode => mode is not null));
    }

    [Fact]
    public void ReplaceHookIsPlacedAtTheCodeOffsetAndTheEntryJumpsThere()
    {
        var (program, tick) = Program();
        var compiled = ScriptCompiler.Compile(program, program.Image, PlayerTick, Mode(tick, HookMode.Replace)).Value!;
        ulong target = program.Methods[tick].Address;
        ulong slot = HookCave.SlotAddress(program.Image, 0);

        var placed = Place(compiled, program, target);

        ulong code = slot + ScriptBlock.CodeOffset;
        Assert.Equal(new uint[] { 0x58000051, 0xD61F0220, (uint)code, (uint)(code >> 32) }, Words(placed.Entry));
        Assert.Equal(compiled.Methods[0].Words, Words(placed.Block)[(ScriptBlock.CodeOffset / 4)..(ScriptBlock.CodeOffset / 4 + compiled.Methods[0].Words.Length)]);
    }

    [Fact]
    public void PrefixHookCallsTheBodyAndEndsByJumpingToTheTrampoline()
    {
        var (program, tick) = Program();
        var compiled = ScriptCompiler.Compile(program, program.Image, PlayerTick, Mode(tick, HookMode.Prefix)).Value!;
        ulong target = program.Methods[tick].Address;
        ulong slot = HookCave.SlotAddress(program.Image, 0);

        var words = Words(Place(compiled, program, target).Block);

        int first = ScriptBlock.CodeOffset / 4;
        int call = Enumerable.Range(first, words.Length - first).First(index => (words[index] & 0xFC000000) == 0x94000000);
        int body = (int)((BranchTarget(words[call], slot + (ulong)call * 4) - slot) / 4);
        Assert.Equal(compiled.Methods[0].Words, words[body..(body + compiled.Methods[0].Words.Length)]);
        Assert.Contains(Enumerable.Range(first, body - first), index => (words[index] & 0xFC000000) == 0x14000000 && BranchTarget(words[index], slot + (ulong)index * 4) == slot);
    }

    [Fact]
    public void BodyWithAnUnknownNameReturnsItsDiagnosticsAndNoMethods()
    {
        var (program, tick) = Program();
        string source = "namespace Game; public partial class Player { void Tick() { Missing.Call(); } }";

        var compiled = ScriptCompiler.Compile(program, program.Image, source, Mode(tick, HookMode.Replace));

        Assert.True(compiled.IsOk, compiled.Error);
        Assert.True(compiled.Value!.HasErrors);
        Assert.Empty(compiled.Value.Methods);
    }

    [Fact]
    public void SourceThatDoesNotParseReturnsDiagnosticsAndNoMethods()
    {
        var (program, tick) = Program();

        var compiled = ScriptCompiler.Compile(program, program.Image, "namespace {", Mode(tick, HookMode.Replace));

        Assert.True(compiled.IsOk, compiled.Error);
        Assert.True(compiled.Value!.HasErrors);
        Assert.Empty(compiled.Value.Methods);
    }

    [Fact]
    public void ACallToAnotherMethodOfTheScriptIsPlacedAtThatMethodsAddress()
    {
        var (program, tick) = Program();
        string source = "namespace Game; public partial class Player { void Tick() { Helper(); } static void Helper() { } }";
        var compiled = ScriptCompiler.Compile(program, program.Image, source, Mode(tick, HookMode.Replace)).Value!;
        Assert.False(compiled.HasErrors, string.Join("; ", compiled.Diagnostics.Select(d => d.Message)));
        Assert.Equal(2, compiled.Methods.Count);
        var call = Assert.Single(compiled.Methods[0].Fixups, fixup => fixup.Kind == FixupKind.CallScript);
        Assert.Equal(1, call.Value);

        var placed = Place(compiled, program, program.Methods[tick].Address);

        ulong code = HookCave.SlotAddress(program.Image, 0) + ScriptBlock.CodeOffset;
        ulong helper = code + (ulong)((compiled.Methods[0].Words.Length * 4 + 15) / 16 * 16);
        Assert.Equal(helper, BranchTarget(Words(placed.Block)[ScriptBlock.CodeOffset / 4 + call.WordIndex], code + (ulong)call.WordIndex * 4));
        Assert.Equal(compiled.Methods[1].Words, Words(placed.Block)[(int)((helper - HookCave.SlotAddress(program.Image, 0)) / 4)..][..compiled.Methods[1].Words.Length]);
    }
}
