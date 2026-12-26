using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class VariableRenamesTests
{
    [Theory]
    [InlineData("count", true)]
    [InlineData("_count2", true)]
    [InlineData("2count", false)]
    [InlineData("my-name", false)]
    [InlineData("naïve", false)]
    [InlineData("class", false)]
    [InlineData("", false)]
    public void ValidatesIdentifiers(string name, bool valid)
    {
        Assert.Equal(valid, VariableRenames.Validate(name, []).IsOk);
    }

    [Fact]
    public void RejectsNameAlreadyUsedInMethod()
    {
        var result = VariableRenames.Validate("text", ["text", "flag"]);
        Assert.False(result.IsOk);
        Assert.Equal("name is already used in this method", result.Error);
    }

    [Fact]
    public void RenameStoresNameForMethodAndKeepsOriginalKey()
    {
        var renames = new VariableRenames();
        var result = renames.Rename(42, "text", "playerName", ["text", "flag"]);
        Assert.True(result.IsOk);
        Assert.Equal("playerName", renames.ForMethod(42)["text"]);
        Assert.Empty(renames.ForMethod(43));
    }

    [Fact]
    public void RenameToAnotherVariableNameFailsAndChangesNothing()
    {
        var renames = new VariableRenames();
        var result = renames.Rename(42, "text", "flag", ["text", "flag"]);
        Assert.False(result.IsOk);
        Assert.Empty(renames.ForMethod(42));
    }

    [Fact]
    public void EmptyNameRestoresOriginal()
    {
        var renames = new VariableRenames();
        renames.Rename(42, "text", "playerName", ["text"]);
        var result = renames.Rename(42, "text", "   ", ["text"]);
        Assert.True(result.IsOk);
        Assert.Equal("text", result.Value);
        Assert.Empty(renames.ForMethod(42));
        Assert.Null(renames.Save());
    }

    [Fact]
    public void SaveAndLoadRoundTrip()
    {
        var renames = new VariableRenames();
        renames.Rename(7, "flag", "isReady", ["flag"]);
        renames.Rename(900, "item2", "enemy", ["item2"]);
        string? json = renames.Save();
        Assert.NotNull(json);
        var loaded = VariableRenames.Load(json);
        Assert.Equal("isReady", loaded.ForMethod(7)["flag"]);
        Assert.Equal("enemy", loaded.ForMethod(900)["item2"]);
    }

    [Fact]
    public void LoadSkipsInvalidStoredNames()
    {
        var loaded = VariableRenames.Load("{\"5\":{\"text\":\"bad name\",\"flag\":\"ok\"}}");
        Assert.False(loaded.ForMethod(5).ContainsKey("text"));
        Assert.Equal("ok", loaded.ForMethod(5)["flag"]);
    }

    [Fact]
    public void LoadIgnoresMalformedJson()
    {
        Assert.Empty(VariableRenames.Load("{not json").ForMethod(1));
        Assert.Empty(VariableRenames.Load(null).ForMethod(1));
    }

    [Fact]
    public void ParameterRenameIsSavedUnderItsMetadataName()
    {
        var renames = new VariableRenames();
        Assert.True(renames.Rename(42, "amount", "damage", ["amount", "hits"]).IsOk);
        Assert.Equal("{\"42\":{\"amount\":\"damage\"}}", renames.Save());
    }

    [Fact]
    public void ParameterRenameToKeywordIsRefused()
    {
        var renames = new VariableRenames();
        var result = renames.Rename(42, "amount", "class", ["amount"]);
        Assert.False(result.IsOk);
        Assert.Equal("name is a C# keyword", result.Error);
        Assert.Empty(renames.ForMethod(42));
    }

    [Fact]
    public void RenameBackToOriginalNameRemovesTheEntry()
    {
        var renames = new VariableRenames();
        renames.Rename(42, "text", "playerName", ["text"]);
        var result = renames.Rename(42, "text", "text", ["text"]);
        Assert.True(result.IsOk);
        Assert.Empty(renames.ForMethod(42));
        Assert.Null(renames.Save());
    }

    [Fact]
    public void LoadSkipsNullEntries()
    {
        var loaded = VariableRenames.Load("{\"5\":null,\"6\":{\"text\":null,\"flag\":\"ok\"}}");
        Assert.Empty(loaded.ForMethod(5));
        Assert.False(loaded.ForMethod(6).ContainsKey("text"));
        Assert.Equal("ok", loaded.ForMethod(6)["flag"]);
    }

    [Fact]
    public void LoadSkipsRenamesToTheOriginalName()
    {
        var loaded = VariableRenames.Load("{\"5\":{\"text\":\"text\"}}");
        Assert.Empty(loaded.ForMethod(5));
        Assert.Null(loaded.Save());
    }
}
