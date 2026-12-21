using CppSpy.Core.Analysis;
using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptClassMarkerTests
{
    [Fact]
    public void AClassAppliedHookIsMarkedSoItIsReappliedAsAClass()
    {
        var hook = new HookRecord(1, HookKind.CSharp, "Player.Tick", "class method, replace, 1 method(s)", 0x1000, [], "Game.Player::Tick()", "class Player {}");

        Assert.True(Workspace.IsClassScript(hook));
    }

    [Fact]
    public void ASingleMethodHookIsNotMarkedAsAClass()
    {
        var hook = new HookRecord(2, HookKind.CSharp, "Tick", "replace, 1 method(s)", 0x1000, [], "Game.Player::Tick()", "void Tick() {}");

        Assert.False(Workspace.IsClassScript(hook));
    }

    [Fact]
    public void AnotherKindIsNeverAClassScript()
    {
        var hook = new HookRecord(3, HookKind.Method, "Tick", "class method, replace", 0x1000, [], "Game.Player::Tick()", "");

        Assert.False(Workspace.IsClassScript(hook));
    }

    [Fact]
    public void ThePackEntryKeepsTheMarkerAndDefaultsToOff()
    {
        var entry = new HookPackEntry(HookKind.CSharp, "Game.Player::Tick()", "Player.Tick", "class Player {}");

        Assert.False(entry.ClassScript);
        Assert.True(entry with { ClassScript = true } is { ClassScript: true });
    }
}
