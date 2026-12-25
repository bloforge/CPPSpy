using CppSpy.Core.Scripting.Completion;

namespace CppSpy.Core.Tests;

public class NameUsesTests
{
    private static IReadOnlyList<(int Start, int Length)> At(string source)
    {
        int caret = source.IndexOf('|');
        return NameUses.At(source.Remove(caret, 1), caret);
    }

    [Fact]
    public void Every_use_of_the_name_at_the_caret_is_found()
    {
        Assert.Equal([(4, 6), (16, 6)], At("int he|alth = 1; health++; healthy = 2;"));
    }

    [Fact]
    public void A_caret_at_the_end_of_a_name_counts()
    {
        Assert.Equal([(0, 1), (6, 1)], At("a| = 1;a++;"));
    }

    [Fact]
    public void Names_in_strings_and_comments_are_skipped()
    {
        Assert.Empty(At("x| = \"x\"; // x"));
    }

    [Fact]
    public void Keywords_and_single_uses_are_not_marked()
    {
        Assert.Empty(At("in|t a = 1; int b = 2;"));
        Assert.Empty(At("a|bc = 1;"));
    }
}
