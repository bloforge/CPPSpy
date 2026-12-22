using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class LineCommentsTests
{
    [Fact]
    public void Lines_are_commented_at_the_smallest_indent()
    {
        Assert.Equal(new[] { "    // if (a)", "", "    //     Run();" }, LineComments.Toggle(new[] { "    if (a)", "", "        Run();" }));
    }

    [Fact]
    public void Commented_lines_are_uncommented()
    {
        Assert.Equal(new[] { "    a();", "    b();" }, LineComments.Toggle(new[] { "    // a();", "    //b();" }));
    }

    [Fact]
    public void Partly_commented_lines_are_commented_again()
    {
        Assert.Equal(new[] { "// // a();", "// b();" }, LineComments.Toggle(new[] { "// a();", "b();" }));
    }
}
