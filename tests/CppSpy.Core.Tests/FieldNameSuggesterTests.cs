using CppSpy.Core.Naming;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class FieldNameSuggesterTests
{
    [Fact]
    public void CamelCaseLowersTheFirstLetterOfTheSimpleName()
    {
        Assert.Equal("inventory", FieldNameSuggester.CamelCase("Game.Inventory"));
        Assert.Equal("list", FieldNameSuggester.CamelCase("System.Collections.Generic.List`1"));
        Assert.Equal("player", FieldNameSuggester.CamelCase("Outer/Player"));
    }

    [Fact]
    public void CamelCaseRejectsNamesThatAreNotIdentifiers()
    {
        Assert.Null(FieldNameSuggester.CamelCase(null));
        Assert.Null(FieldNameSuggester.CamelCase(""));
        Assert.Null(FieldNameSuggester.CamelCase("A-B"));
        Assert.Null(FieldNameSuggester.CamelCase("9Lives"));
        Assert.Null(FieldNameSuggester.CamelCase("__Compiler"));
    }

    [Fact]
    public void ObfuscatedFieldGetsTheCamelCaseOfItsType()
    {
        var result = FieldNameSuggester.Suggest(new[] { new FieldNameSuggester.Slot(7, 1, "a", "Game.Inventory", true) });
        Assert.Equal(new[] { (7, "inventory") }, result);
    }

    [Fact]
    public void ReadableFieldsAreNeverSuggestedAndTakeTheirNameFirst()
    {
        var result = FieldNameSuggester.Suggest(new[]
        {
            new FieldNameSuggester.Slot(0, 1, "inventory", "Game.Inventory", false),
            new FieldNameSuggester.Slot(1, 1, "b", "Game.Inventory", true),
        });
        Assert.Equal(new[] { (1, "inventory2") }, result);
    }

    [Fact]
    public void CollisionsInOneTypeGetNumericSuffixes()
    {
        var result = FieldNameSuggester.Suggest(new[]
        {
            new FieldNameSuggester.Slot(0, 1, "a", "Game.Inventory", true),
            new FieldNameSuggester.Slot(1, 1, "b", "Game.Inventory", true),
            new FieldNameSuggester.Slot(2, 2, "c", "Game.Inventory", true),
        });
        Assert.Equal(new[] { (0, "inventory"), (1, "inventory2"), (2, "inventory") }, result);
    }

    [Fact]
    public void FieldsWithoutAReadableTypeAreSkipped()
    {
        var result = FieldNameSuggester.Suggest(new[] { new FieldNameSuggester.Slot(0, 1, "a", null, true) });
        Assert.Empty(result);
    }
}
