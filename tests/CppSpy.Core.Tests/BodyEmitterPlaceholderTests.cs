using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class BodyEmitterPlaceholderTests
{
    [Fact]
    public void ExpectedTypeWinsOverTheValueType()
    {
        Assert.Same(CsType.Single, BodyEmitter.PlaceholderType(CsType.Single, CsType.Int32));
    }

    [Fact]
    public void ValueTypeIsUsedWhenNothingIsExpected()
    {
        Assert.Same(CsType.Int32, BodyEmitter.PlaceholderType(null, CsType.Int32));
        Assert.Same(CsType.Bool, BodyEmitter.PlaceholderType(CsType.Unknown, CsType.Bool));
    }

    [Fact]
    public void TypesThatCannotBeWrittenStayUntyped()
    {
        Assert.Null(BodyEmitter.PlaceholderType(null, CsType.Unknown));
        Assert.Null(BodyEmitter.PlaceholderType(CsType.Void, CsType.Unknown));
        Assert.Null(BodyEmitter.PlaceholderType(new CsType(CsKind.Pointer, "byte*", 64), CsType.Int32));
        Assert.Null(BodyEmitter.PlaceholderType(new CsType(CsKind.Struct), CsType.Unknown));
    }
}
