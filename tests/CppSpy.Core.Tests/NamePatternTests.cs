using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class NamePatternTests
{
    [Theory]
    [InlineData("get_Is*Premium*", "get_IsPremiumUser", true)]
    [InlineData("get_Is*Premium*", "get_isPREMIUM", true)]
    [InlineData("get_Is*Premium*", "set_IsPremium", false)]
    [InlineData("Is?ip", "IsVip", true)]
    [InlineData("Is?ip", "IsVvip", false)]
    [InlineData("Update", "Update", true)]
    [InlineData("Update", "LateUpdate", false)]
    [InlineData("a+b", "a+b", true)]
    public void MatchesMethodNames(string pattern, string name, bool expected)
    {
        Assert.Equal(expected, NamePattern.Parse(pattern).Value!.IsMatch(name));
    }

    [Fact]
    public void QualifiedPatternMatchesTypeAndMethod()
    {
        var pattern = NamePattern.Parse("*.Player.get_Health").Value!;
        Assert.True(pattern.Qualified);
        Assert.True(pattern.IsMatch("Game.Player", "get_Health"));
        Assert.False(pattern.IsMatch("Game.Enemy", "get_Health"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("*")]
    [InlineData("*?*")]
    public void RefusesEmptyOrTooBroadPatterns(string pattern) => Assert.False(NamePattern.Parse(pattern).IsOk);
}
