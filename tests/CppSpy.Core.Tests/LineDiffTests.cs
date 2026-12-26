using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class LineDiffTests
{
    private static string Shape(string oldText, string newText) =>
        string.Join(" ", LineDiff.Compare(oldText, newText).Select(row => row.Change switch
        {
            "same" => $"={row.OldText}",
            "added" => $"+{row.NewText}",
            "removed" => $"-{row.OldText}",
            _ => $"{row.OldText}>{row.NewText}",
        }));

    [Theory]
    [InlineData("a\nb\nc", "a\nb\nc", "=a =b =c")]
    [InlineData("a\nc", "a\nb\nc", "=a +b =c")]
    [InlineData("a\nb\nc", "a\nc", "=a -b =c")]
    [InlineData("a\nb\nc", "a\nx\nc", "=a b>x =c")]
    [InlineData("", "a\nb", "+a +b")]
    [InlineData("a\nb", "", "-a -b")]
    [InlineData("a\r\nb\r\n", "a\nb\n", "=a =b")]
    [InlineData("a\nb\nc\nd\ne", "a\nx\nc\ny\ne", "=a b>x =c d>y =e")]
    [InlineData("a\nb\n", "a\nb", "=a =b")]
    [InlineData("a\nb", "a\nb\n\n", "=a =b +")]
    public void LinesUpChanges(string oldText, string newText, string expected) => Assert.Equal(expected, Shape(oldText, newText));

    [Fact]
    public void NumbersLinesOnBothSides()
    {
        var last = LineDiff.Compare("a\nc", "a\nb\nc")[^1];
        Assert.Equal(2, last.OldLine);
        Assert.Equal(3, last.NewLine);
    }

    [Fact]
    public void RebuildsBothTextsAndKeepsTheLongestCommonPart()
    {
        var random = new Random(3);
        for (int round = 0; round < 300; round++)
        {
            var olds = Enumerable.Range(0, random.Next(1, 25)).Select(_ => random.Next(4).ToString()).ToArray();
            var news = Enumerable.Range(0, random.Next(1, 25)).Select(_ => random.Next(4).ToString()).ToArray();
            var rows = LineDiff.Compare(string.Join('\n', olds), string.Join('\n', news));
            Assert.Equal(olds, rows.Where(row => row.OldLine is not null).Select(row => row.OldText));
            Assert.Equal(news, rows.Where(row => row.NewLine is not null).Select(row => row.NewText));
            Assert.Equal(LongestCommon(olds, news), rows.Count(row => row.Change == "same"));
        }
    }

    [Fact]
    public void HandlesLargeUnrelatedTexts() =>
        Assert.Equal(6000, LineDiff.Compare(string.Join('\n', Enumerable.Range(0, 5000)), string.Join('\n', Enumerable.Range(10000, 6000))).Count);

    private static int LongestCommon(string[] olds, string[] news)
    {
        var table = new int[olds.Length + 1, news.Length + 1];
        for (int i = 1; i <= olds.Length; i++)
            for (int j = 1; j <= news.Length; j++)
                table[i, j] = olds[i - 1] == news[j - 1] ? table[i - 1, j - 1] + 1 : Math.Max(table[i - 1, j], table[i, j - 1]);
        return table[olds.Length, news.Length];
    }
}
