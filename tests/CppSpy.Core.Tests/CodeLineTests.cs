using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CodeLineTests
{
    [Theory]
    [InlineData("12", 40, 12)]
    [InlineData(" 7 ", 7, 7)]
    [InlineData("1", 1, 1)]
    public void AcceptsNumbersInRange(string text, int lineCount, int expected)
    {
        var result = CodeLine.Parse(text, lineCount);
        Assert.True(result.IsOk);
        Assert.Equal(expected, result.Value);
    }

    [Theory]
    [InlineData("0", 10, "enter a line from 1 to 10")]
    [InlineData("11", 10, "enter a line from 1 to 10")]
    [InlineData("1a", 10, "enter a line number")]
    [InlineData("-3", 10, "enter a line number")]
    [InlineData("", 10, "enter a line number")]
    [InlineData("1234567890", 2000000000, "enter a line number")]
    public void RejectsOtherInput(string text, int lineCount, string error)
    {
        Assert.Equal(error, CodeLine.Parse(text, lineCount).Error);
    }
}
