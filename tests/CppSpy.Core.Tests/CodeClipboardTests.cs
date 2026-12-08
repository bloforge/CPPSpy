using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CodeClipboardTests
{
    [Fact]
    public void MarkdownFencesCSharpWithThreeBackticks()
    {
        Assert.Equal("```csharp\nint x;\n```\n", CodeClipboard.Markdown("int x;", "C#"));
    }

    [Fact]
    public void MarkdownDropsTrailingNewlines()
    {
        Assert.Equal("```cpp\nint x;\n```\n", CodeClipboard.Markdown("int x;\n\n", "C++"));
    }

    [Fact]
    public void MarkdownLeavesLanguageEmptyForOtherSyntax()
    {
        Assert.Equal("```\na`b\n```\n", CodeClipboard.Markdown("a`b", ""));
    }

    [Fact]
    public void MarkdownFenceIsLongerThanAnyBacktickRunInTheCode()
    {
        Assert.Equal("````csharp\nx ``` y\n````\n", CodeClipboard.Markdown("x ``` y", "C#"));
    }
}
