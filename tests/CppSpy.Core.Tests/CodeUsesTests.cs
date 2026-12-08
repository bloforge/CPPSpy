using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CodeUsesTests
{
    private static SourceDoc Assignment()
    {
        var builder = new SourceBuilder();
        builder.Ref("count", RefKind.Variable, 7, "count").Write(" = ");
        builder.Ref("count", RefKind.Variable, 7, "count").Write(" + ");
        builder.Ref("total", RefKind.Variable, 7, "total").Write(" ");
        builder.Ref("count", RefKind.Variable, 8, "count");
        return builder.Build();
    }

    [Fact]
    public void VariableUsesMatchByNameWithinTheSameMethod()
    {
        var doc = Assignment();
        Assert.Equal("count = count + total count", doc.Text);
        var uses = CodeUses.Of(doc, doc.Refs[0]);
        Assert.Equal(new[] { 0, 8 }, uses.Select(use => use.Start));
    }

    [Fact]
    public void VariableUsesOfAnotherNameAreSeparate()
    {
        var doc = Assignment();
        var uses = CodeUses.Of(doc, doc.Refs[2]);
        Assert.Single(uses);
        Assert.Equal(16, uses[0].Start);
    }

    [Fact]
    public void SameNameInAnotherMethodIsNotAUse()
    {
        var doc = Assignment();
        var uses = CodeUses.Of(doc, doc.Refs[0]);
        Assert.DoesNotContain(doc.Refs[3], uses);
    }

    [Fact]
    public void FieldAndVariableWithTheSameNameAreDifferentSymbols()
    {
        var doc = new SourceBuilder()
            .Ref("count", RefKind.Variable, 7, "count")
            .Write(" ")
            .Ref("count", RefKind.Field, 7)
            .Build();
        Assert.Single(CodeUses.Of(doc, doc.Refs[0]));
        Assert.Equal(RefKind.Field, CodeUses.Of(doc, doc.Refs[1])[0].Kind);
    }

    [Fact]
    public void AddressReferencesAreNotSymbols()
    {
        var address = new CodeRef(0, 1, RefKind.Address, 3);
        Assert.False(CodeUses.SameSymbol(address, address));
    }
}
