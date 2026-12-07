using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class BraceFoldsTests
{
    [Fact]
    public void FoldsAMultiLineBlockFromOpeningToClosingBrace()
    {
        Assert.Equal(new[] { (1, 5) }, BraceFolds.Find("a{\nb}"));
    }

    [Fact]
    public void SkipsASingleLineBlock()
    {
        Assert.Empty(BraceFolds.Find("a{b}"));
    }

    [Fact]
    public void ReturnsNestedBlocksInStartOrder()
    {
        Assert.Equal(new[] { (0, 7), (2, 5) }, BraceFolds.Find("{\n{\n}\n}"));
    }

    [Fact]
    public void IgnoresBracesInsideStringLiterals()
    {
        Assert.Equal(new[] { (10, 13) }, BraceFolds.Find("x = \"{}\";\n{\n}"));
    }

    [Fact]
    public void IgnoresBracesInsideLineComments()
    {
        Assert.Equal(new[] { (5, 8) }, BraceFolds.Find("// {\n{\n}"));
    }

    [Fact]
    public void IgnoresAnUnmatchedClosingBrace()
    {
        Assert.Equal(new[] { (2, 5) }, BraceFolds.Find("}\n{\n}"));
    }
}
