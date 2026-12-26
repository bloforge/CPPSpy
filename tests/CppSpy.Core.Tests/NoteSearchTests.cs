using CppSpy.Core.Explorer;

namespace CppSpy.Core.Tests;

public class NoteSearchTests
{
    private static readonly Dictionary<string, string> Notes = new()
    {
        ["Player"] = "main character",
        ["Enemy::Attack(int)"] = "deals damage",
        ["Shop::price"] = "set by server",
    };

    [Fact]
    public void MatchesNoteText()
    {
        Assert.Equal(["Enemy::Attack(int)"], NoteNodes.Matching(Notes, "DAMAGE").Keys);
    }

    [Fact]
    public void MatchesNoteKey()
    {
        Assert.Equal(["Shop::price"], NoteNodes.Matching(Notes, "shop").Keys);
    }

    [Fact]
    public void EmptyQueryMatchesNothing()
    {
        Assert.Empty(NoteNodes.Matching(Notes, ""));
    }
}
