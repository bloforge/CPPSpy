using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ConstantsSurrogateTests
{
    [Fact]
    public void PairedSurrogatesAreKept()
    {
        Assert.Equal("\uD83D\uDE00", Constants.EscapeString("\uD83D\uDE00"));
    }

    [Fact]
    public void LoneHighSurrogateIsEscaped()
    {
        Assert.Equal("a\\uD83Db", Constants.EscapeString("a\uD83Db"));
    }

    [Fact]
    public void LoneLowSurrogateIsEscaped()
    {
        Assert.Equal("\\uDE00", Constants.EscapeString("\uDE00"));
    }
}
