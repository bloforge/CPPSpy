using CppSpy.Core.Scripting.Apk;

namespace CppSpy.Core.Tests;

public class ApkChangesTests
{
    [Fact]
    public void MergeKeepsTheBaseWhenTheOtherHasNoReplacement()
    {
        var merged = new ApkChanges([1], [2], null, "lib/x.so").Merge(new ApkChanges());
        Assert.Equal(new byte[] { 1 }, merged.Library);
        Assert.Equal(new byte[] { 2 }, merged.Metadata);
        Assert.Equal("lib/x.so", merged.LibraryEntry);
        Assert.Null(merged.Assets);
    }

    [Fact]
    public void MergeTakesTheOtherReplacementsAndAssetsWithTheOtherWinning()
    {
        var baseChanges = new ApkChanges(Assets: new Dictionary<string, byte[]> { ["a"] = [1], ["b"] = [2] });
        var other = new ApkChanges([9], [8], new Dictionary<string, byte[]> { ["b"] = [3], ["c"] = [4] }, "lib/y.so");
        var merged = baseChanges.Merge(other);
        Assert.Equal(new byte[] { 9 }, merged.Library);
        Assert.Equal(new byte[] { 8 }, merged.Metadata);
        Assert.Equal("lib/y.so", merged.LibraryEntry);
        Assert.Equal(new byte[] { 1 }, merged.Assets!["a"]);
        Assert.Equal(new byte[] { 3 }, merged.Assets!["b"]);
        Assert.Equal(new byte[] { 4 }, merged.Assets!["c"]);
        Assert.Equal(3, merged.Assets!.Count);
    }

    [Fact]
    public void ScriptingAssembliesFactoryNamesTheUnityJsonEntry()
    {
        var changes = ApkChanges.ScriptingAssemblies("{}"u8.ToArray());
        Assert.Equal("assets/bin/Data/ScriptingAssemblies.json", ApkChanges.ScriptingAssembliesPath);
        Assert.Equal("{}"u8.ToArray(), changes.Assets![ApkChanges.ScriptingAssembliesPath]);
        Assert.Null(changes.Library);
    }
}
