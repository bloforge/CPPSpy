using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CodeTextMatchTests
{
    private const string Body = "void Foo()\n{\n    var url = \"https://x\";\n// comment line with https\n    Foo(URL);\n}\n";

    [Fact]
    public void ReturnsTrimmedMatchingLinesWithOneBasedNumbers()
    {
        var hits = CodeTextMatch.Lines(Body, "url");

        Assert.Equal(new[] { (3, "var url = \"https://x\";"), (5, "Foo(URL);") }, hits);
    }

    [Fact]
    public void SkipsCommentLines()
    {
        Assert.Empty(CodeTextMatch.Lines(Body, "comment"));
    }

    [Fact]
    public void KeepsCodeThatEndsWithACommentMarker()
    {
        Assert.Equal(new[] { (1, "x = 1; // tag") }, CodeTextMatch.Lines("x = 1; // tag", "tag"));
    }

    [Fact]
    public void EmptyQueryMatchesNothing()
    {
        Assert.Empty(CodeTextMatch.Lines(Body, ""));
    }

    [Fact]
    public void AcceptsCrLfLineEndings()
    {
        var hits = CodeTextMatch.Lines("first\r\n  second line\r\nthird\r\n", "second");

        Assert.Equal(new[] { (2, "second line") }, hits);
    }
}
