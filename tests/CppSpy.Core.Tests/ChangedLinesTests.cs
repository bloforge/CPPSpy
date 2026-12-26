using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class ChangedLinesTests
{
    [Fact]
    public void Edited_and_added_lines_are_marked() => Assert.Equal(new HashSet<int> { 2, 4 }, ChangedLines.Of("a\nb\nc", "a\nB\nc\nd"));

    [Fact]
    public void A_removed_line_marks_the_line_before_it() => Assert.Equal(new HashSet<int> { 1 }, ChangedLines.Of("a\nb\nc", "a\nc"));

    [Fact]
    public void Equal_text_marks_nothing() => Assert.Empty(ChangedLines.Of("a\r\nb", "a\nb"));

    [Fact]
    public void A_blank_line_added_at_the_end_is_marked() => Assert.Equal(new HashSet<int> { 3 }, ChangedLines.Of("a\nb", "a\nb\n\n"));
}
