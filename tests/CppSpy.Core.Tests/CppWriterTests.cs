using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class CppWriterTests
{
    [Fact]
    public void WritesTypesNestedTwoLevelsDeep()
    {
        var fixture = new BindingFixture();
        int inner = fixture.NestedClass(fixture.Player, "Inner");
        fixture.NestedClass(inner, "Deep");
        var program = fixture.Build();
        string text = new CppWriter(program, new MethodDecompiler(program)).WriteType(fixture.Player, includeBodies: false).Text;
        Assert.Contains("Inner_t", text);
        Assert.Contains("Deep_t", text);
    }

    [Theory]
    [InlineData(false, "enum Game_State_t : uint8_t")]
    [InlineData(true, "enum Game_State_t\n")]
    public void NamesTheUnderlyingTypeOfEnumsThatAreNotInt(bool isInt, string expected)
    {
        var fixture = new BindingFixture();
        int state = fixture.Enum("Game", "State", isInt ? fixture.Int : fixture.Byte);
        var program = fixture.Build();
        string text = new CppWriter(program, new MethodDecompiler(program)).WriteType(state, includeBodies: false).Text;
        Assert.Contains(expected, text);
    }
}
