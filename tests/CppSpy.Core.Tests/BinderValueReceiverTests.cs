using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderValueReceiverTests
{
    [Fact]
    public void Instance_method_on_a_number_is_refused_with_a_precise_message()
    {
        var fixture = new BindingFixture();
        fixture.Method(fixture.SystemInt32, "ToString", fixture.String);

        var script = Binder.Bind(SyntaxTree.Parse("public class C { public string F() { int x = 1; return x.ToString(); } }"), fixture.Symbols(), new BindOptions());

        Assert.Contains(script.Diagnostics, d => d.Code == "SC0001" && d.Message == "instance methods on numbers and bool are not supported in scripts yet");
        Assert.DoesNotContain(script.Diagnostics, d => d.Code == "CS1061");
    }

    [Fact]
    public void Missing_method_on_a_number_is_still_refused_as_missing()
    {
        var script = Binder.Bind(SyntaxTree.Parse("public class C { public void F() { int x = 1; x.NoSuchMethod(); } }"), new BindingFixture().Symbols(), new BindOptions());

        Assert.Contains(script.Diagnostics, d => d.Code == "CS1061");
    }
}
