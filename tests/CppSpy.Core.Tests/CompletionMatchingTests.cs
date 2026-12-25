using CppSpy.Core.Scripting.Completion;

namespace CppSpy.Core.Tests;

public class CompletionMatchingTests
{
    private static CompletionList List(params string[] names) =>
        new(0, 0, names.Select(name => new CompletionItem(name, CompletionKind.Method, name)).ToList());

    [Theory]
    [InlineData("GetComponent", "gc")]
    [InlineData("GetComponent", "GCo")]
    [InlineData("GetComponentInChildren", "gcic")]
    [InlineData("m_Health", "mh")]
    [InlineData("UIText", "uit")]
    [InlineData("Vector3Int", "v3i")]
    public void Word_starts_match(string text, string prefix)
    {
        Assert.True(CompletionList.WordStarts(text, prefix));
    }

    [Theory]
    [InlineData("GetComponent", "gx")]
    [InlineData("GetComponent", "cg")]
    [InlineData("GetComponent", "")]
    [InlineData("health", "hx")]
    public void Other_letters_do_not_match(string text, string prefix)
    {
        Assert.False(CompletionList.WordStarts(text, prefix));
    }

    [Fact]
    public void Word_start_matches_are_listed_after_prefix_matches()
    {
        var names = List("GetComponent", "gcCount", "Garbage", "Collect").Matching("gc").Select(item => item.Text).ToArray();

        Assert.Equal(["gcCount", "GetComponent"], names);
    }
}
