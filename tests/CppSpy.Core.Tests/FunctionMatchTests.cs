using CppSpy.Core.Explorer;

namespace CppSpy.Core.Tests;

public class FunctionMatchTests
{
    [Fact]
    public void FindsFunctionByAlias()
    {
        var function = new Function { Addr = 0x1000, Name = "Foo$$Update" };
        function.AddAlias("Bar$$Update");
        Assert.True(ExplorerBuilder.FunctionMatches(function, "bar$$"));
    }

    [Fact]
    public void FindsRenamedFunctionByDemangledName()
    {
        var function = new Function { Addr = 0x1000, Name = "_ZN3fooEv", Demangled = "foo()", UserName = "start" };
        Assert.True(ExplorerBuilder.FunctionMatches(function, "foo()"));
    }

    [Fact]
    public void RejectsOtherNames()
    {
        var function = new Function { Addr = 0x1000, Name = "sub_1000" };
        Assert.False(ExplorerBuilder.FunctionMatches(function, "player"));
    }
}
