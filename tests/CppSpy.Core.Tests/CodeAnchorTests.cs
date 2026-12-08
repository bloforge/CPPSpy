using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CodeAnchorTests
{
    private static SourceDoc Doubled()
    {
        var builder = new SourceBuilder();
        builder.Ref("Foo", RefKind.Method, 5).Write(" ").Ref("Foo", RefKind.Method, 5).Line();
        builder.Write("...");
        return builder.Build();
    }

    private static SourceDoc Shifted()
    {
        var builder = new SourceBuilder();
        builder.Write("Hello").Line();
        builder.Ref("Foo", RefKind.Method, 5).Write(" ").Ref("Foo", RefKind.Method, 5).Line();
        return builder.Build();
    }

    [Fact]
    public void CaptureRecordsKindIdAndOccurrenceOfTheReference()
    {
        var doc = Doubled();
        Assert.Equal("Foo Foo\n...", doc.Text);
        var anchor = CodeAnchors.Capture(doc, 5);
        Assert.Equal(RefKind.Method, anchor.Kind);
        Assert.Equal(5, anchor.Id);
        Assert.Equal(1, anchor.Occurrence);
        Assert.Equal(5.0 / 11, anchor.Fraction, 10);
    }

    [Fact]
    public void CaptureWithoutReferenceKeepsOnlyTheFraction()
    {
        var anchor = CodeAnchors.Capture(Doubled(), 9);
        Assert.Null(anchor.Kind);
        Assert.Equal(9.0 / 11, anchor.Fraction, 10);
    }

    [Fact]
    public void ResolveFindsTheSameOccurrenceInAnotherDocument()
    {
        var anchor = CodeAnchors.Capture(Doubled(), 5);
        Assert.Equal(10, CodeAnchors.Resolve(Shifted(), anchor));
    }

    [Fact]
    public void ResolveUsesTheFirstOccurrenceForOccurrenceZero()
    {
        var anchor = CodeAnchors.Capture(Doubled(), 0);
        Assert.Equal(6, CodeAnchors.Resolve(Shifted(), anchor));
    }

    [Fact]
    public void ResolveUsesTheLastOccurrenceWhenTheIndexIsPastTheEnd()
    {
        var anchor = new CodeAnchor(RefKind.Method, 5, 7, 0);
        Assert.Equal(10, CodeAnchors.Resolve(Shifted(), anchor));
    }

    [Fact]
    public void ResolveFallsBackToTheFractionWhenTheReferenceIsMissing()
    {
        var anchor = new CodeAnchor(RefKind.Field, 9, 0, 0.5);
        Assert.Equal(7, CodeAnchors.Resolve(Shifted(), anchor));
    }

    [Fact]
    public void EmptyDocumentResolvesToZero()
    {
        var empty = new SourceBuilder().Build();
        Assert.Equal(0, CodeAnchors.Resolve(empty, CodeAnchors.Capture(empty, 0)));
    }
}
