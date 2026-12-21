using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CSharpWriterClashTests
{
    private static readonly HashSet<string> SystemKeys = new(StringComparer.Ordinal) { "Random`0", "Object`0" };

    [Fact]
    public void UnityRandomIsQualifiedWhenSystemIsImported()
    {
        Assert.True(CSharpWriter.ClashesWithSystemUsing("Random`0", new HashSet<string> { "UnityEngine" }, SystemKeys, systemUsed: true));
    }

    [Fact]
    public void NameIsLeftAloneWhenNoSystemUsingIsWritten()
    {
        Assert.False(CSharpWriter.ClashesWithSystemUsing("Random`0", new HashSet<string> { "UnityEngine" }, SystemKeys, systemUsed: false));
    }

    [Fact]
    public void NameWithoutSystemCounterpartIsLeftAlone()
    {
        Assert.False(CSharpWriter.ClashesWithSystemUsing("Vector3`0", new HashSet<string> { "UnityEngine" }, SystemKeys, systemUsed: true));
    }

    [Fact]
    public void SystemOnlyNameIsLeftAlone()
    {
        Assert.False(CSharpWriter.ClashesWithSystemUsing("Random`0", new HashSet<string> { "System" }, SystemKeys, systemUsed: true));
    }
}
