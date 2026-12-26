using CppSpy.Core.Explorer;

namespace CppSpy.Core.Tests;

public class ScriptMatchTests
{
    [Theory]
    [InlineData("Game.Player", "PlayerHealth", "health")]
    [InlineData("Game.Player", "PlayerHealth", "game.pl")]
    [InlineData("Game.Player", "PlayerHealth", "Game.Player.PlayerHealth")]
    [InlineData("Game.Player", "PlayerHealth", "player.playerh")]
    [InlineData("Game.Player", "PlayerHealth", "PlayerHealth.cs")]
    [InlineData("Game.Player", "PlayerHealth", "Game.Player.PlayerHealth.cs")]
    public void MatchesNameNamespaceOrFullName(string ns, string name, string query) => Assert.True(ExplorerBuilder.ScriptMatches(ns, name, query));

    [Theory]
    [InlineData("Game", "PlayerHealth", "Enemy.PlayerHealth")]
    [InlineData("", "PlayerHealth", ".PlayerHealth")]
    [InlineData("Game", "PlayerHealth", ".cs")]
    [InlineData("Game", "PlayerHealth", "Enemy.cs")]
    public void RejectsOtherScripts(string ns, string name, string query) => Assert.False(ExplorerBuilder.ScriptMatches(ns, name, query));
}
