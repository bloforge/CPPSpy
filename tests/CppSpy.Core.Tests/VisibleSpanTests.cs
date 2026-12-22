using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class VisibleSpanTests
{
    [Fact]
    public void A_span_over_several_lines_stops_at_the_first()
    {
        Assert.Equal(new TextSpan(0, 5), VisibleSpan.Of("first\r\nsecond", new TextSpan(0, 13)));
    }

    [Fact]
    public void Leading_space_is_left_out()
    {
        Assert.Equal(new TextSpan(3, 4), VisibleSpan.Of("\n  name", new TextSpan(0, 7)));
    }

    [Fact]
    public void An_empty_span_grows_to_the_word()
    {
        Assert.Equal(new TextSpan(4, 4), VisibleSpan.Of("int name", new TextSpan(4, 0)));
    }

    [Fact]
    public void An_empty_span_after_the_code_marks_the_last_character()
    {
        Assert.Equal(new TextSpan(4, 1), VisibleSpan.Of("a = b \n}", new TextSpan(5, 0)));
    }

    [Fact]
    public void A_diagnostic_without_a_place_has_no_span()
    {
        Assert.Null(VisibleSpan.Of("text", new TextSpan(0, 0)));
        Assert.Null(VisibleSpan.Of("text", new TextSpan(9, 1)));
    }
}
