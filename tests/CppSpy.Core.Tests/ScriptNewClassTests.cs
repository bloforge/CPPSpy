using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptNewClassTests
{
    [Fact]
    public void TheKeyIsTheQualifiedNameWithTheClassPrefix()
    {
        var key = ScriptNewClass.KeyOf("namespace Mods; public class Helper { }");

        Assert.Equal("class:Mods.Helper", key.Value);
    }

    [Fact]
    public void AClassWithoutANamespaceHasNoNamespaceInTheKey()
    {
        Assert.Equal("class:Helper", ScriptNewClass.KeyOf("public class Helper : MonoBehaviour { }").Value);
    }

    [Fact]
    public void TwoClassesInOneScriptAreRefused()
    {
        var key = ScriptNewClass.KeyOf("public class A { } public class B { }");

        Assert.False(key.IsOk);
        Assert.Equal("a new script must declare exactly one class", key.Error);
    }

    [Fact]
    public void ASourceThatDoesNotParseIsRefused()
    {
        var key = ScriptNewClass.KeyOf("namespace {");

        Assert.False(key.IsOk);
        Assert.Equal("the source does not parse", key.Error);
    }
}
