using CppSpy.Core.Explorer;

namespace CppSpy.Core.Tests;

public class SearchPoolRankTests
{
    private static ExplorerNode Node(string title) => new() { Kind = NodeKind.Method, Title = title };

    [Fact]
    public void EmptyQueryReturnsNothing()
    {
        var pool = new[] { Node("Game.Player.Heal(int)") };
        Assert.Empty(SearchPool.Rank(pool, "  ", 10));
    }

    [Fact]
    public void ExactNameComesFirst()
    {
        var pool = new[] { Node("Game.Player.HealAll()"), Node("Game.Player.Heal(int)"), Node("Game.Player.GetHeal()") };
        var ranked = SearchPool.Rank(pool, "heal", 10);
        Assert.Equal("Game.Player.Heal(int)", ranked[0].Title);
    }

    [Fact]
    public void InitialsFindCamelCaseMember()
    {
        var pool = new[] { Node("Game.Unit.PlayerHealth"), Node("Game.Unit.Shield") };
        var ranked = SearchPool.Rank(pool, "PH", 10);
        Assert.Single(ranked);
        Assert.Equal("Game.Unit.PlayerHealth", ranked[0].Title);
    }

    [Fact]
    public void SubsequenceFindsMember()
    {
        var pool = new[] { Node("Game.Unit.PlayerHealth"), Node("Game.Unit.Shield") };
        var ranked = SearchPool.Rank(pool, "plyhlth", 10);
        Assert.Single(ranked);
    }

    [Fact]
    public void LimitIsApplied()
    {
        var pool = Enumerable.Range(0, 50).Select(i => Node($"Game.Item{i}.Heal")).ToList();
        Assert.Equal(5, SearchPool.Rank(pool, "heal", 5).Count);
    }
}
