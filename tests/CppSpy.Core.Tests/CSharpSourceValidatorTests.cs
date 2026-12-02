using CppSpy.Core.Il2Cpp;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class CSharpSourceValidatorTests
{
    [Fact]
    public void AcceptsValidCSharp()
    {
        var issues = CSharpSourceValidator.Validate(
            "namespace Example; public sealed class Player { public int Score => 5; }",
            "Player.cs");

        Assert.Empty(issues);
    }

    [Fact]
    public void ReportsSyntaxErrorsWithFileAndLocation()
    {
        var issues = CSharpSourceValidator.Validate(
            "namespace Example; public sealed class Player { public int Score => ; }",
            "Player.cs");

        var issue = Assert.Single(issues);
        Assert.Equal("Player.cs", issue.FilePath);
        Assert.StartsWith("CS", issue.Id);
        Assert.True(issue.Line > 0);
        Assert.True(issue.Column > 0);
    }
}
