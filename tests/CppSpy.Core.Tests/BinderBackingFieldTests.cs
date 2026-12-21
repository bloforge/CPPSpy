using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderBackingFieldTests
{
    private static BoundScript Bind(string source, BindingFixture fixture) =>
        Binder.Bind(SyntaxTree.Parse(source), fixture.Symbols(), new BindOptions());

    [Fact]
    public void CompileSafeBackingFieldNameBindsToTheGameField()
    {
        var fixture = new BindingFixture();
        fixture.Field(fixture.Player, "<bgbb>k__BackingField", fixture.String);
        var script = Bind("namespace Game; public class Player { public void Set(string a) { _bgbb_k__BackingField = a; } }", fixture);

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void PlainNameOfAGameFieldStillBinds()
    {
        var fixture = new BindingFixture();
        fixture.Field(fixture.Player, "health", fixture.Int);
        var script = Bind("namespace Game; public class Player { public int Get() { return health; } }", fixture);

        Assert.Empty(script.Diagnostics);
    }

    [Fact]
    public void MangledNameOfAPlainFieldIsNotBound()
    {
        var fixture = new BindingFixture();
        fixture.Field(fixture.Player, "health", fixture.Int);
        var script = Bind("namespace Game; public class Player { public int Get() { return _health_; } }", fixture);

        Assert.NotEmpty(script.Diagnostics);
    }
}
