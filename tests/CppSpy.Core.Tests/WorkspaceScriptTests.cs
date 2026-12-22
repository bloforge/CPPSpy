using System.Buffers.Binary;
using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;

namespace CppSpy.Core.Tests;

public sealed class WorkspaceScriptTests : IDisposable
{
    private const string Recovered = "namespace Game; public partial class Player { void Tick() { } void Other() { } }";
    private const string Edited = "namespace Game; public partial class Player { void Tick() { } void Other() { int x = 1; } }";
    private const string ScriptTick = "namespace Game; public partial class Player { void Tick() { } }";
    private const uint LdrX17 = 0x58000051, BrX17 = 0xD61F0220;

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-workspace-" + Guid.NewGuid().ToString("N"));

    public WorkspaceScriptTests() => Directory.CreateDirectory(_folder);

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static Il2CppProgram Program()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        fixture.Method(fixture.Player, "Other", fixture.Void, isVirtual: true);
        var program = fixture.Build();
        for (int i = 0; i < program.Methods.Length; i++) program.MethodByAddress[program.Methods[i].Address] = i;
        program.Image.Il2Cpp = program;
        return program;
    }

    private static Workspace Open(Il2CppProgram program) => Workspace.Attach(program.Image, Project.Create(program.Image).Unwrap());

    private static ulong Address(Il2CppProgram program, string name) => program.Methods.Single(method => method.Name == name).Address;

    private static byte[] Bytes(BinaryImage image, ulong address) => image.ReadAt(address, HookCave.EntrySize)!.Value.ToArray();

    private static uint Word(byte[] bytes, int index) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(index * 4));

    [Fact]
    public void ApplyScriptReplacesTheMethodWithAJumpIntoTheCave()
    {
        var program = Program();
        using var workspace = Open(program);
        ulong target = Address(program, "Tick");
        byte[] before = Bytes(workspace.Image, target);

        var applied = workspace.ApplyScript("Tick", "Player::Tick()", target, ScriptTick);

        Assert.True(applied.IsOk, applied.Error);
        Assert.Equal(HookKind.CSharp, applied.Value!.Kind);
        Assert.Equal(target, applied.Value.Target);
        Assert.Single(workspace.Hooks());
        Assert.Single(workspace.Scripts());
        var after = Bytes(workspace.Image, target);
        Assert.NotEqual(before, after);
        Assert.Equal(new[] { LdrX17, BrX17 }, new[] { Word(after, 0), Word(after, 1) });
    }

    [Fact]
    public void RemovingTheHookRestoresTheOriginalBytesAndForgetsTheScript()
    {
        var program = Program();
        using var workspace = Open(program);
        ulong target = Address(program, "Tick");
        byte[] before = Bytes(workspace.Image, target);
        var applied = workspace.ApplyScript("Tick", "Player::Tick()", target, ScriptTick);
        Assert.True(applied.IsOk, applied.Error);

        var removed = workspace.RemoveHook(applied.Value!.Id);

        Assert.True(removed.IsOk, removed.Error);
        Assert.Empty(workspace.Hooks());
        Assert.Empty(workspace.Scripts());
        Assert.Equal(before, Bytes(workspace.Image, target));
    }

    [Fact]
    public async Task ADraftCompiledOnAnotherThreadIsAppliedLater()
    {
        var program = Program();
        using var workspace = Open(program);
        ulong target = Address(program, "Tick");
        byte[] before = Bytes(workspace.Image, target);

        var draft = await Task.Run(workspace.DraftScript("Tick", "Player::Tick()", target, ScriptTick));

        Assert.True(draft.IsOk, draft.Error);
        Assert.Empty(workspace.Hooks());
        Assert.Equal(before, Bytes(workspace.Image, target));
        Assert.True(workspace.ApplyDraft(draft.Value!).IsOk);
        Assert.Single(workspace.Hooks());
    }

    [Fact]
    public void ADraftIsRefusedWhenTheHooksChangedMeanwhile()
    {
        var program = Program();
        using var workspace = Open(program);
        var draft = workspace.DraftClassScript(Edited, Recovered)();
        Assert.True(draft.IsOk, draft.Error);
        Assert.True(workspace.ApplyScript("Tick", "Player::Tick()", Address(program, "Tick"), ScriptTick).IsOk);

        var applied = workspace.ApplyDraft(draft.Value!);

        Assert.False(applied.IsOk);
        Assert.Contains("hooks changed", applied.Error, StringComparison.Ordinal);
        Assert.Single(workspace.Hooks());
    }

    [Fact]
    public void ApplyingTheSameKeyAgainReplacesTheOldHook()
    {
        var program = Program();
        using var workspace = Open(program);
        ulong target = Address(program, "Tick");

        Assert.True(workspace.ApplyScript("Tick", "Player::Tick()", target, ScriptTick).IsOk);
        var second = workspace.ApplyScript("Tick", "Player::Tick()", target, ScriptTick);

        Assert.True(second.IsOk, second.Error);
        Assert.Equal(second.Value!.Id, Assert.Single(workspace.Hooks()).Id);
        Assert.Single(workspace.Scripts());
    }

    [Fact]
    public void ApplyScriptRefusesAnAddressThatIsNotAMethod()
    {
        var program = Program();
        using var workspace = Open(program);

        var applied = workspace.ApplyScript("Tick", "Player::Tick()", 0x1234, ScriptTick);

        Assert.False(applied.IsOk);
        Assert.Contains("is not a method of this build", applied.Error);
        Assert.Empty(workspace.Hooks());
    }

    [Fact]
    public void CheckScriptReportsAReadyHookWithoutChangingTheImage()
    {
        var program = Program();
        using var workspace = Open(program);
        ulong target = Address(program, "Tick");
        byte[] before = Bytes(workspace.Image, target);

        var checkedScript = workspace.CheckScript(target, ScriptTick);

        Assert.True(checkedScript.IsOk, checkedScript.Error);
        Assert.Equal("ready to hook", checkedScript.Value);
        Assert.Equal(before, Bytes(workspace.Image, target));
        Assert.Empty(workspace.Hooks());
    }

    [Fact]
    public void ApplyClassScriptHooksOnlyTheMethodThatChanged()
    {
        var program = Program();
        using var workspace = Open(program);

        var applied = workspace.ApplyClassScript("Player", Edited, Recovered);

        Assert.True(applied.IsOk, applied.Error);
        var record = Assert.Single(applied.Value!);
        Assert.Equal("Player.Other", record.Name);
        Assert.True(Workspace.IsClassScript(record));
        Assert.Equal(record.Id, Assert.Single(workspace.Hooks()).Id);
        Assert.Equal(Address(program, "Other"), record.Target);
    }

    [Fact]
    public void ApplyClassScriptIgnoresErrorsInMethodsThatDidNotChange()
    {
        var program = Program();
        using var workspace = Open(program);
        const string recovered = "namespace Game; public partial class Player { void Tick() { Missing.Call(); } void Other() { } }";
        const string edited = "namespace Game; public partial class Player { void Tick() { Missing.Call(); } void Other() { int x = 1; } }";

        var applied = workspace.ApplyClassScript("Player", edited, recovered);

        Assert.True(applied.IsOk, applied.Error);
        Assert.Equal("Player.Other", Assert.Single(applied.Value!).Name);
        Assert.Single(workspace.Scripts());
    }

    [Fact]
    public void AClassScriptHookFileKeepsOnlyTheChangedMethodAndLoadsIntoAnotherProject()
    {
        var program = Program();
        const string recovered = "namespace Game; public partial class Player { void Tick() { Missing.Call(); } void Other() { } }";
        const string edited = "namespace Game; public partial class Player { void Tick() { Missing.Call(); } void Other() { int x = 1; } }";
        string path = Path.Combine(_folder, "player.hooks.json");
        using (var workspace = Open(program))
        {
            Assert.True(workspace.ApplyClassScript("Player", edited, recovered).IsOk);
            Assert.True(workspace.SaveHookPack(path).IsOk);
        }
        var entry = Assert.Single(Workspace.LoadHookPack(path).Value!);
        using var other = Open(Program());

        var applied = other.ApplyClassScript(entry.Name, entry.Input, recovered);

        Assert.DoesNotContain("Missing", entry.Input);
        Assert.Contains("int x = 1;", entry.Input);
        Assert.True(applied.IsOk, applied.Error);
        Assert.Equal("Player.Other", Assert.Single(other.Hooks()).Name);
    }

    [Fact]
    public void AClassScriptRecordStoresTheChangedMethodWithoutTheBlankLinesOfTheOthers()
    {
        var program = Program();
        using var workspace = Open(program);
        const string recovered = "namespace Game\n{\n    public partial class Player\n    {\n        void Tick()\n        {\n        }\n\n        void Other()\n        {\n        }\n    }\n}\n";
        string edited = recovered.Replace("void Other()\n        {\n", "void Other()\n        {\n            int x = 1;\n");

        var applied = workspace.ApplyClassScript("Player", edited, recovered);

        Assert.True(applied.IsOk, applied.Error);
        string input = Assert.Single(workspace.Scripts()).Source;
        Assert.DoesNotContain("Tick", input);
        var lines = input.Split('\n');
        Assert.DoesNotContain(lines.Zip(lines.Skip(1)), pair => string.IsNullOrWhiteSpace(pair.First) && string.IsNullOrWhiteSpace(pair.Second));
        Assert.Contains("int x = 1;", input);
    }

    [Fact]
    public void ApplyClassScriptTellsOverloadsWithTheSameParameterCountApart()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "Set", fixture.Void, false, true, ("value", fixture.Int));
        fixture.Method(fixture.Player, "Set", fixture.Void, false, true, ("value", fixture.Float));
        var program = fixture.Build();
        for (int i = 0; i < program.Methods.Length; i++) program.MethodByAddress[program.Methods[i].Address] = i;
        program.Image.Il2Cpp = program;
        using var workspace = Open(program);
        const string recovered = "namespace Game; public partial class Player { void Set(int value) { } void Set(float value) { } }";
        const string both = "namespace Game; public partial class Player { void Set(int value) { int a = 1; } void Set(float value) { int b = 2; } }";
        const string floatOnly = "namespace Game; public partial class Player { void Set(int value) { } void Set(float value) { int b = 2; } }";
        Assert.Equal(2, workspace.ApplyClassScript("Player", both, recovered).Value!.Count);

        var applied = workspace.ApplyClassScript("Player", floatOnly, recovered);

        Assert.True(applied.IsOk, applied.Error);
        ulong floatSet = program.Methods[1].Address;
        Assert.Equal(floatSet, Assert.Single(workspace.Hooks()).Target);
        Assert.Equal(floatSet, Assert.Single(workspace.Scripts()).Method);
    }

    [Fact]
    public void AClassScriptHookKeepsTheWholeEditedTextAsItsInput()
    {
        var program = Program();
        using var workspace = Open(program);

        Assert.True(workspace.ApplyClassScript("Player", Edited, Recovered).IsOk);

        Assert.Equal(Edited, Assert.Single(workspace.Hooks()).Input);
        Assert.DoesNotContain("Tick", Assert.Single(workspace.Scripts()).Source);
    }

    [Fact]
    public void ApplyClassScriptWithTheRecoveredTextHooksNothing()
    {
        var program = Program();
        using var workspace = Open(program);

        var applied = workspace.ApplyClassScript("Player", Recovered, Recovered);

        Assert.True(applied.IsOk, applied.Error);
        Assert.Empty(applied.Value!);
        Assert.Empty(workspace.Hooks());
    }

    [Fact]
    public void ApplyClassScriptBackToTheRecoveredTextRemovesTheHook()
    {
        var program = Program();
        using var workspace = Open(program);
        ulong target = Address(program, "Other");
        byte[] before = Bytes(workspace.Image, target);
        Assert.True(workspace.ApplyClassScript("Player", Edited, Recovered).IsOk);

        var reverted = workspace.ApplyClassScript("Player", Recovered, Recovered);

        Assert.True(reverted.IsOk, reverted.Error);
        Assert.Empty(reverted.Value!);
        Assert.Empty(workspace.Hooks());
        Assert.Empty(workspace.Scripts());
        Assert.Equal(before, Bytes(workspace.Image, target));
    }

    [Fact]
    public void ApplyClassScriptRemovesTheHookOfARevertedMethodAndKeepsTheOther()
    {
        var program = Program();
        using var workspace = Open(program);
        const string both = "namespace Game; public partial class Player { void Tick() { int y = 2; } void Other() { int x = 1; } }";
        Assert.Equal(2, workspace.ApplyClassScript("Player", both, Recovered).Value!.Count);

        var applied = workspace.ApplyClassScript("Player", Edited, Recovered);

        Assert.True(applied.IsOk, applied.Error);
        Assert.Equal("Player.Other", Assert.Single(workspace.Hooks()).Name);
        Assert.Equal(Address(program, "Other"), Assert.Single(workspace.Scripts()).Method);
    }

    [Fact]
    public void HookFileRoundTripsAClassScriptEntry()
    {
        var program = Program();
        using var workspace = Open(program);
        Assert.True(workspace.ApplyClassScript("Player", Edited, Recovered).IsOk);
        string path = Path.Combine(_folder, "player.hooks.json");

        var saved = workspace.SaveHookPack(path);
        var loaded = Workspace.LoadHookPack(path);

        Assert.True(saved.IsOk, saved.Error);
        Assert.Equal(1, saved.Value);
        Assert.True(loaded.IsOk, loaded.Error);
        var entry = Assert.Single(loaded.Value!);
        Assert.Equal(HookKind.CSharp, entry.Kind);
        Assert.True(entry.ClassScript);
        Assert.Equal(new HookKeys(program).Method(program.Methods[1]), entry.Key);
    }

    [Fact]
    public void RevertAllPatchesClearsScriptHooksAndTheImage()
    {
        var program = Program();
        using var workspace = Open(program);
        ulong target = Address(program, "Tick");
        byte[] before = Bytes(workspace.Image, target);
        Assert.True(workspace.ApplyScript("Tick", "Player::Tick()", target, ScriptTick).IsOk);

        workspace.RevertAllPatches();

        Assert.Empty(workspace.Hooks());
        Assert.Empty(workspace.Scripts());
        Assert.Empty(workspace.Image.Patches);
        Assert.Equal(before, Bytes(workspace.Image, target));
    }

    [Fact]
    public void TurningAScriptHookOffRestoresTheBytesAndOnAgainPatchesThem()
    {
        var program = Program();
        using var workspace = Open(program);
        ulong target = Address(program, "Tick");
        byte[] before = Bytes(workspace.Image, target);
        var applied = workspace.ApplyScript("Tick", "Player::Tick()", target, ScriptTick);
        Assert.True(applied.IsOk, applied.Error);
        byte[] hooked = Bytes(workspace.Image, target);

        Assert.True(workspace.SetHookEnabled(applied.Value!.Id, false).IsOk);
        Assert.Equal(before, Bytes(workspace.Image, target));
        Assert.True(workspace.SetHookEnabled(applied.Value.Id, true).IsOk);

        Assert.Equal(hooked, Bytes(workspace.Image, target));
        Assert.Single(workspace.Scripts());
    }

    [Fact]
    public void RevertingAPatchOwnedByAScriptHookIsRefused()
    {
        var program = Program();
        using var workspace = Open(program);
        var applied = workspace.ApplyScript("Tick", "Player::Tick()", Address(program, "Tick"), ScriptTick);
        Assert.True(applied.IsOk, applied.Error);
        long offset = applied.Value!.Offsets[0];

        var reverted = workspace.RevertPatch(offset);

        Assert.False(reverted.IsOk);
        Assert.Contains("turn the hook off", reverted.Error);
        Assert.Single(workspace.Hooks());
    }

    [Fact]
    public void ApplyScriptWithABrokenBodyIsRefusedAndLeavesTheImageAlone()
    {
        var program = Program();
        using var workspace = Open(program);
        ulong target = Address(program, "Tick");
        byte[] before = Bytes(workspace.Image, target);

        var applied = workspace.ApplyScript("Tick", "Player::Tick()", target, "namespace Game; public partial class Player { void Tick() { Missing.Call(); } }");

        Assert.False(applied.IsOk);
        Assert.Empty(workspace.Hooks());
        Assert.Empty(workspace.Scripts());
        Assert.Equal(before, Bytes(workspace.Image, target));
    }

    [Fact]
    public void ApplyClassScriptThatDoesNotParseIsRefused()
    {
        var program = Program();
        using var workspace = Open(program);

        var applied = workspace.ApplyClassScript("Player", "namespace {", Recovered);

        Assert.False(applied.IsOk);
        Assert.Empty(workspace.Hooks());
    }

    [Fact]
    public void ExportPatchedWritesTheHookAndItsCodeIntoANewLibrary()
    {
        using var workspace = OpenElf();
        Assert.True(workspace.ApplyScript("Tick", "Player::Tick()", ElfMethod, ScriptTick).IsOk);
        string path = Path.Combine(_folder, "libil2cpp.so");

        var exported = workspace.ExportPatched(path);

        Assert.True(exported.IsOk, exported.Error);
        var reloaded = ElfLoader.Load(File.ReadAllBytes(path), path);
        Assert.True(reloaded.IsOk, reloaded.Error);
        var entry = Bytes(reloaded.Value!, ElfMethod);
        Assert.Equal(new[] { LdrX17, BrX17 }, new[] { Word(entry, 0), Word(entry, 1) });
        ulong cave = ((ulong)Word(entry, 3) << 32) | Word(entry, 2);
        Assert.Contains(reloaded.Value!.Segments, segment => segment.Type == "LOAD" && segment.IsExec && cave >= segment.Addr && cave < segment.Addr + segment.MemSize);
    }

    [Fact]
    public void ExportPatchedRebuildsAClassScriptWhoseUntouchedMethodDoesNotCompile()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        fixture.Method(fixture.Player, "Other", fixture.Void, isVirtual: true);
        var program = fixture.Build();
        var image = ElfLoader.Load(ElfTransactionTests.MakeLibrary(), "libil2cpp.so").Unwrap();
        image.Il2Cpp = program;
        program.Methods[0].Address = ElfMethod;
        program.Methods[1].Address = ElfOther;
        program.MethodByAddress[ElfMethod] = 0;
        program.MethodByAddress[ElfOther] = 1;
        using var workspace = Workspace.Attach(image, Project.Create(image).Unwrap());
        const string recovered = "namespace Game; public partial class Player { void Tick() { Missing.Call(); } void Other() { } }";
        const string edited = "namespace Game; public partial class Player { void Tick() { Missing.Call(); } void Other() { int x = 1; } }";
        Assert.True(workspace.ApplyClassScript("Player", edited, recovered).IsOk);
        string path = Path.Combine(_folder, "libil2cpp.so");

        var exported = workspace.ExportPatched(path);

        Assert.True(exported.IsOk, exported.Error);
        var entry = Bytes(ElfLoader.Load(File.ReadAllBytes(path), path).Unwrap(), ElfOther);
        Assert.Equal(new[] { LdrX17, BrX17 }, new[] { Word(entry, 0), Word(entry, 1) });
    }

    private const ulong ElfOther = 0x2C0;

    private const ulong ElfMethod = 0x280;

    private static Workspace OpenElf()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        var program = fixture.Build();
        var image = ElfLoader.Load(ElfTransactionTests.MakeLibrary(), "libil2cpp.so").Unwrap();
        image.Il2Cpp = program;
        program.Methods[0].Address = ElfMethod;
        program.MethodByAddress[ElfMethod] = 0;
        return Workspace.Attach(image, Project.Create(image).Unwrap());
    }
}
