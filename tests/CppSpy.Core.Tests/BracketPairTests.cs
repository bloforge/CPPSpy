using CppSpy.Core.Scripting.Completion;

namespace CppSpy.Core.Tests;

public class BracketPairTests
{
    private static (int, int)? At(string source)
    {
        int caret = source.IndexOf('|');
        return BracketPair.At(source.Remove(caret, 1), caret);
    }

    [Fact]
    public void A_caret_before_an_open_bracket_finds_its_close()
    {
        Assert.Equal((2, 7), At("a |(b(c)) d"));
    }

    [Fact]
    public void A_caret_after_a_close_bracket_finds_its_open()
    {
        Assert.Equal((1, 6), At("a(b(c))| d"));
    }

    [Fact]
    public void A_close_bracket_before_the_caret_wins_over_an_open_after_it()
    {
        Assert.Equal((1, 3), At("f(x)|(y)"));
    }

    [Fact]
    public void Brackets_in_strings_and_comments_are_skipped()
    {
        Assert.Equal((0, 12), At("|{ \"}\" // }\n }"));
    }

    [Fact]
    public void Nothing_is_found_away_from_brackets_or_without_a_match()
    {
        Assert.Null(At("a |b (c)"));
        Assert.Null(At("|(a"));
        Assert.Null(At("(a]|"));
    }
}
