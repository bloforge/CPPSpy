using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptNewClassTests
{
    private const int ObjectType = 5;

    [Fact]
    public void ADeclaredClassBecomesANewClassUnderObject()
    {
        var described = ScriptNewClass.Describe("namespace Mods; public class Helper { void Tick() { } }", ObjectType);

        Assert.True(described.IsOk, described.Error);
        Assert.Equal("Mods", described.Value!.Namespace);
        Assert.Equal("Helper", described.Value.Name);
        Assert.Equal(ObjectType, described.Value.ParentTypeIndex);
        Assert.Equal(16u, described.Value.InstanceSize);
        Assert.Empty(described.Value.Fields);
        Assert.Equal(ScriptNewClass.ImageName, described.Value.ImageName);
    }

    [Fact]
    public void TheKeyIsTheQualifiedNameWithTheClassPrefix()
    {
        var described = ScriptNewClass.Describe("namespace Mods; public class Helper { }", ObjectType).Value!;

        Assert.Equal("class:Mods.Helper", ScriptNewClass.Key(described));
    }

    [Fact]
    public void AClassWithoutANamespaceHasAnEmptyNamespaceInTheKey()
    {
        var described = ScriptNewClass.Describe("public class Helper { }", ObjectType).Value!;

        Assert.Equal("", described.Namespace);
        Assert.Equal("class:Helper", ScriptNewClass.Key(described));
    }

    [Fact]
    public void ABaseClassIsRefusedForNow()
    {
        var described = ScriptNewClass.Describe("public class Helper : MonoBehaviour { }", ObjectType);

        Assert.False(described.IsOk);
        Assert.Equal("a new script class must derive from object for now", described.Error);
    }

    [Fact]
    public void FieldsAreRefusedForNow()
    {
        var described = ScriptNewClass.Describe("public class Helper { public int speed; }", ObjectType);

        Assert.False(described.IsOk);
        Assert.Equal("fields in new script classes are not supported yet", described.Error);
    }

    [Fact]
    public void TwoClassesInOneScriptAreRefused()
    {
        var described = ScriptNewClass.Describe("public class A { } public class B { }", ObjectType);

        Assert.False(described.IsOk);
        Assert.Equal("a new script must declare exactly one class", described.Error);
    }

    [Fact]
    public void ASourceThatDoesNotParseIsRefused()
    {
        var described = ScriptNewClass.Describe("namespace {", ObjectType);

        Assert.False(described.IsOk);
        Assert.Equal("the source does not parse", described.Error);
    }
}
