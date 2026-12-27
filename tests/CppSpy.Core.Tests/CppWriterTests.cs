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
}
