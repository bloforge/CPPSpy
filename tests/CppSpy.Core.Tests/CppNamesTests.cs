using CppSpy.Core.Decompiler;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CppNamesTests
{
    [Theory]
    [InlineData(Et.I4, "Int32U5BU5D_t*")]
    [InlineData(Et.U4, "UInt32U5BU5D_t*")]
    [InlineData(Et.I1, "SByteU5BU5D_t*")]
    [InlineData(Et.U2, "UInt16U5BU5D_t*")]
    [InlineData(Et.U8, "UInt64U5BU5D_t*")]
    [InlineData(Et.I, "IntPtrU5BU5D_t*")]
    [InlineData(Et.String, "StringU5BU5D_t*")]
    public void NamesPrimitiveArraysLikeIl2Cpp(byte element, string expected)
    {
        var program = new BindingFixture().Build();
        var builder = new SourceBuilder();
        CppNames.WriteType(builder, program, new TypeRef { Code = Et.SzArray, Element = new TypeRef { Code = element } });
        Assert.Equal(expected, builder.Build().Text);
    }

    [Fact]
    public void WritesEnumAsItsUnderlyingType()
    {
        var fixture = new BindingFixture();
        int state = fixture.Enum("Game", "State", fixture.Byte);
        var program = fixture.Build();
        var builder = new SourceBuilder();
        CppNames.WriteType(builder, program, program.TypeTable.Get(fixture.ClassOf(state)));
        Assert.Equal("uint8_t", builder.Build().Text);
    }
}
