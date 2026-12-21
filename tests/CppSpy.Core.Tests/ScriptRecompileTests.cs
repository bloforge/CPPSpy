using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptRecompileTests
{
    private const string Source = "namespace Game; public partial class Player { void Tick() { } }";

    private static Il2CppProgram Build(bool withHelperFirst)
    {
        var fixture = new BindingFixture();
        if (withHelperFirst) fixture.Method(fixture.Player, "Settle", fixture.Void, isVirtual: true);
        fixture.Method(fixture.Player, "Tick", fixture.Void, isVirtual: true);
        return fixture.Build();
    }

    [Fact]
    public void ACSharpHookRecompilesOnTheMethodMatchedByKeyInTheNewBuild()
    {
        var older = Build(withHelperFirst: false);
        var newer = Build(withHelperFirst: true);
        int oldTick = new HookKeys(older).FindMethod("Game.Player::Tick()")!.Value;
        int newTick = new HookKeys(newer).FindMethod("Game.Player::Tick()")!.Value;
        var match = new BuildMatch(
            new Dictionary<int, int> { [older.Types.Length - 1] = newer.Types.Length - 1 },
            new Dictionary<int, string> { [0] = "name" },
            [new MethodMatch(oldTick, newTick, "name")],
            0,
            0);
        var translator = new HookTranslator(older, newer, match);

        var entry = translator.Translate(new HookPackEntry(HookKind.CSharp, "Game.Player::Tick()", "Tick", Source));

        Assert.True(entry.IsOk, entry.Error);
        int method = new HookKeys(newer).FindMethod(entry.Value!.Key)!.Value;
        var compiled = ScriptCompiler.Compile(newer, newer.Image, entry.Value.Input, new ScriptCompileOptions { Bind = new BindOptions(method, HookMode.Replace) });
        var choice = ScriptHookTarget.Find(compiled.Value!);
        Assert.True(choice.IsOk, choice.Error);
        Assert.Equal(newTick, choice.Value!.MethodIndex);
        Assert.Equal(newer.Methods[newTick].Address, newer.Methods[choice.Value.MethodIndex].Address);
        Assert.NotEqual(older.Methods[oldTick].Address, newer.Methods[newTick].Address);
    }

    [Fact]
    public void ACSharpHookWithoutAMatchInTheNewBuildIsRefused()
    {
        var older = Build(withHelperFirst: false);
        var newer = Build(withHelperFirst: true);
        var match = new BuildMatch(new Dictionary<int, int>(), new Dictionary<int, string>(), [], 0, 0);
        var translator = new HookTranslator(older, newer, match);

        var entry = translator.Translate(new HookPackEntry(HookKind.CSharp, "Game.Player::Tick()", "Tick", Source));

        Assert.False(entry.IsOk);
        Assert.Equal("the method has no match in this build", entry.Error);
    }
}
