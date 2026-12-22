using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class BinderInheritedMemberTests
{
    private static BindingFixture Fixture()
    {
        var fixture = new BindingFixture();
        fixture.Field(fixture.Player, "health", fixture.Int);
        fixture.Field(fixture.Player, "Count", fixture.Int, isStatic: true);
        int getter = fixture.Method(fixture.Player, "get_Speed", fixture.Float);
        int setter = fixture.Method(fixture.Player, "set_Speed", fixture.Void, parameters: ("value", fixture.Float));
        fixture.Property(fixture.Player, "Speed", getter, setter);
        fixture.Method(fixture.Player, "Heal", fixture.Void, parameters: ("amount", fixture.Int));
        return fixture;
    }

    private static BoundScript Bind(string body) =>
        Binder.Bind(SyntaxTree.Parse($"public class Fresh : Game.Player {{ private int score; public void Heal(int amount, int extra) {{ }} public void Run() {{ {body} }} }}"), Fixture().Symbols(), new BindOptions());

    [Theory]
    [InlineData("health = 3;")]
    [InlineData("this.health = 3;")]
    [InlineData("score = health + 1;")]
    [InlineData("Speed = Speed + 1f;")]
    [InlineData("this.Speed = 2f;")]
    [InlineData("Heal(3);")]
    [InlineData("this.Heal(3);")]
    [InlineData("base.Heal(3);")]
    [InlineData("Heal(3, 4);")]
    [InlineData("Count = 2;")]
    [InlineData("Fresh other = this; other.Heal(1); other.health = 2;")]
    public void A_new_class_uses_the_members_of_its_game_class(string body) => Assert.Empty(Bind(body).Diagnostics);

    [Fact]
    public void An_unknown_member_is_still_an_error()
    {
        Assert.Equal("CS0103", Assert.Single(Bind("mana = 3;").Diagnostics).Code);
        Assert.Equal("CS1061", Assert.Single(Bind("this.mana = 3;").Diagnostics).Code);
    }
}
