using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class NameRankTests
{
    [Fact]
    public void EmptyQueryOrCandidateHasNoScore()
    {
        Assert.Null(NameRank.Score("Game.Player.Heal(int)", ""));
        Assert.Null(NameRank.Score("", "heal"));
    }

    [Fact]
    public void NoSubstringMeansNoScore()
    {
        Assert.Null(NameRank.Score("Game.Player.Heal(int)", "shield"));
    }

    [Fact]
    public void ExactMethodNameRanksBeforePrefix()
    {
        int exact = NameRank.Score("Game.Player.Heal(int)", "heal") ?? -1;
        int prefix = NameRank.Score("Game.Player.HealAll()", "heal") ?? -1;
        Assert.True(exact < prefix);
    }

    [Fact]
    public void PrefixRanksBeforeWordStart()
    {
        int prefix = NameRank.Score("Game.Player.HealAll()", "heal") ?? -1;
        int wordStart = NameRank.Score("Game.Player.GetHeal()", "heal") ?? -1;
        Assert.True(prefix < wordStart);
    }

    [Fact]
    public void WordStartRanksBeforeInnerSubstring()
    {
        int wordStart = NameRank.Score("Game.Player.GetHeal()", "heal") ?? -1;
        int inner = NameRank.Score("Game.Player.Xheal", "heal") ?? -1;
        Assert.True(wordStart < inner);
    }

    [Fact]
    public void CamelCaseBoundaryCountsAsWordStart()
    {
        int tier = NameRank.Score("Game.Unit.PlayerHeal", "heal") ?? -1;
        int plain = NameRank.Score("Game.Unit.Xheal", "heal") ?? -1;
        Assert.True(tier < plain);
    }

    [Fact]
    public void UnderscoreCountsAsWordStart()
    {
        int tier = NameRank.Score("unnamed_function_00011034", "function") ?? -1;
        int plain = NameRank.Score("unnamedfunction_00011034", "function") ?? -1;
        Assert.True(tier < plain);
    }

    [Fact]
    public void ShorterCandidateWinsWithinTier()
    {
        int shorter = NameRank.Score("A.Heal()", "heal") ?? -1;
        int longer = NameRank.Score("Game.Unit.Heal()", "heal") ?? -1;
        Assert.True(shorter < longer);
    }

    [Fact]
    public void MatchIsCaseInsensitive()
    {
        Assert.NotNull(NameRank.Score("Game.Player.Heal", "HEAL"));
    }

    [Fact]
    public void InitialsFindCamelCaseName()
    {
        Assert.NotNull(NameRank.Score("Game.Unit.PlayerHealth", "PH"));
    }

    [Fact]
    public void InitialsRankAfterSubstringMatches()
    {
        int initials = NameRank.Score("Game.Unit.PlayerHealth", "PH") ?? -1;
        int substring = NameRank.Score("Game.Unit.Graphics", "ph") ?? -1;
        Assert.True(substring < initials);
    }

    [Fact]
    public void SubsequenceFindsSkippedLetters()
    {
        Assert.NotNull(NameRank.Score("Game.Unit.PlayerHealth", "plyhlth"));
    }

    [Fact]
    public void SubsequenceRanksAfterInitials()
    {
        int initials = NameRank.Score("Game.Unit.PlayerHealth", "PH") ?? -1;
        int subsequence = NameRank.Score("Game.Unit.PlayerHealth", "plyhlth") ?? -1;
        Assert.True(initials < subsequence);
    }

    [Fact]
    public void SubsequenceNeedsLettersInOrder()
    {
        Assert.Null(NameRank.Score("Game.Unit.PlayerHealth", "htlhyalp"));
    }

    [Fact]
    public void FuzzyMatchUsesOnlyMemberName()
    {
        Assert.Null(NameRank.Score("Game.Unit.Shield", "gu"));
    }
}
