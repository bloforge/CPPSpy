using CppSpy.Core.Scripting.Completion;

namespace CppSpy.Core.Tests;

public class ScriptCompletionTests
{
    private static BindingFixture Fixture()
    {
        var fixture = new BindingFixture();
        fixture.Field(fixture.Player, "health", fixture.Int);
        fixture.Field(fixture.Player, "position", fixture.ClassOf(fixture.Vector3));
        fixture.Field(fixture.Player, "<Hidden>k__BackingField", fixture.Int);
        fixture.Field(fixture.Player, "Count", fixture.Int, isStatic: true);
        fixture.Method(fixture.Player, "Heal", fixture.Void, parameters: ("amount", fixture.Int));
        fixture.Method(fixture.Player, "Heal", fixture.Void, parameters: [("amount", fixture.Int), ("reason", fixture.String)]);
        fixture.Method(fixture.Player, "Spawn", fixture.ClassOf(fixture.Player), isStatic: true);
        fixture.Method(fixture.Player, ".ctor", fixture.Void, parameters: ("name", fixture.String));
        return fixture;
    }

    private static CompletionList At(string source)
    {
        int offset = source.IndexOf('|');
        return ScriptCompletion.At(Fixture().Symbols(), source.Remove(offset, 1), offset);
    }

    private static SignatureList? SignaturesAt(string source)
    {
        int offset = source.IndexOf('|');
        return ScriptCompletion.SignaturesAt(Fixture().Symbols(), source.Remove(offset, 1), offset);
    }

    private static string InMethod(string body) =>
        $"using UnityEngine; namespace Game {{ public class Player {{ public void Heal(int amount) {{ Player other = null; {body} }} }} }}";

    private static string[] Names(CompletionList list) => list.Items.Select(item => item.Text).ToArray();

    [Fact]
    public void A_dot_after_a_value_lists_instance_members()
    {
        var names = Names(At(InMethod("other.|")));

        Assert.Contains("health", names);
        Assert.Contains("Heal", names);
        Assert.DoesNotContain("Count", names);
        Assert.DoesNotContain("Spawn", names);
        Assert.DoesNotContain(".ctor", names);
        Assert.DoesNotContain("amount", names);
        Assert.DoesNotContain(names, name => name.Contains('<'));
    }

    [Fact]
    public void A_dot_after_a_type_lists_static_members()
    {
        var names = Names(At(InMethod("Player.|")));

        Assert.Contains("Count", names);
        Assert.Contains("Spawn", names);
        Assert.DoesNotContain("health", names);
    }

    [Fact]
    public void Member_access_is_followed_through_a_chain()
    {
        Assert.Equal(new[] { "x", "y", "z" }, Names(At(InMethod("float f = other.position.|"))));
    }

    [Fact]
    public void The_next_line_does_not_disturb_an_unfinished_member()
    {
        Assert.Contains("health", Names(At(InMethod("other.|\n int next = 3; Heal(next);"))));
    }

    [Theory]
    [InlineData("if (other.|")]
    [InlineData("Heal(other.|)")]
    [InlineData("int a = 1 + other.|;")]
    [InlineData("for (int i = 0; i < other.|; i++) { }")]
    [InlineData("other.| = 5;")]
    public void Members_are_listed_inside_unfinished_code(string body)
    {
        Assert.Contains("health", Names(At(InMethod(body))));
    }

    [Fact]
    public void Members_are_listed_after_return()
    {
        Assert.Contains("health", Names(At("public class Fresh { public int Read(Game.Player other) { return other.| } }")));
    }

    [Fact]
    public void A_typed_prefix_filters_and_marks_the_replaced_text()
    {
        string source = InMethod("other.he|");
        var list = At(source);

        Assert.Equal(source.IndexOf('|') - 2, list.Start);
        Assert.Equal(2, list.Length);
        Assert.Equal(new[] { "health", "Heal" }, Names(list));
    }

    [Fact]
    public void A_bare_name_lists_locals_members_types_and_keywords()
    {
        Assert.Contains("other", Names(At(InMethod("oth|"))));
        Assert.Contains("amount", Names(At(InMethod("am|"))));
        Assert.Contains("health", Names(At(InMethod("hea|"))));
        Assert.Contains("Vector3", Names(At(InMethod("Vec|"))));
        Assert.Contains("return", Names(At(InMethod("ret|"))));
        Assert.Contains("UnityEngine", Names(At(InMethod("Unity|"))));
    }

    [Fact]
    public void Overloads_are_one_entry_with_a_count()
    {
        var item = At(InMethod("other.Heal|")).Items[0];

        Assert.Equal(CompletionKind.Method, item.Kind);
        Assert.Equal("void Heal(int amount) (+1)", item.Detail);
    }

    [Fact]
    public void New_lists_types_only()
    {
        var names = Names(At(InMethod("var v = new Vec|")));

        Assert.Equal(new[] { "Vector3" }, names);
    }

    [Fact]
    public void A_namespace_lists_its_types()
    {
        Assert.Contains("Vector3", Names(At(InMethod("UnityEngine.|"))));
    }

    [Theory]
    [InlineData("string s = \"other.|\";")]
    [InlineData("// other.|\n")]
    [InlineData("/* other.| */")]
    [InlineData("float f = 1.|")]
    public void Nothing_is_listed_in_text_comments_and_numbers(string body)
    {
        Assert.Empty(At(InMethod(body)).Items);
    }

    [Fact]
    public void Members_of_a_new_class_are_listed()
    {
        var names = Names(At("public class Fresh : Game.Player { private int score; public void Win() { this.| } }"));

        Assert.Contains("score", names);
        Assert.Contains("Win", names);
        Assert.Contains("health", names);
    }

    [Fact]
    public void A_field_type_lists_types()
    {
        Assert.Contains("Vector3", Names(At("using UnityEngine; public class Fresh { private Vec| }")));
    }

    [Fact]
    public void Signatures_show_every_overload_and_the_current_argument()
    {
        var signatures = SignaturesAt(InMethod("other.Heal(1, |"));

        Assert.NotNull(signatures);
        Assert.Equal(1, signatures.Argument);
        Assert.Equal(new[] { "void Heal(int amount)", "void Heal(int amount, string reason)" }, signatures.Signatures);
    }

    [Fact]
    public void Signatures_of_a_constructor_are_shown()
    {
        Assert.Equal(new[] { "Player(string name)" }, SignaturesAt(InMethod("other = new Player(|"))!.Signatures);
    }

    [Fact]
    public void A_nested_call_shows_the_inner_method()
    {
        Assert.Equal(0, SignaturesAt(InMethod("Heal(other.Heal(|, 2)"))!.Argument);
    }

    [Fact]
    public void No_signature_is_shown_outside_a_call()
    {
        Assert.Null(SignaturesAt(InMethod("Heal(1); |")));
        Assert.Null(SignaturesAt(InMethod("if (|")));
    }

    private static string? InfoAt(string source)
    {
        int offset = source.IndexOf('|');
        return ScriptCompletion.InfoAt(Fixture().Symbols(), source.Remove(offset, 1), offset);
    }

    [Fact]
    public void Hovering_a_method_shows_each_overload()
    {
        Assert.Equal("void Heal(int amount)\nvoid Heal(int amount, string reason)", InfoAt(InMethod("other.He|al(1);")));
    }

    [Fact]
    public void Hovering_a_field_or_local_shows_its_type()
    {
        Assert.Contains("int", InfoAt(InMethod("int a = other.hea|lth;")));
        Assert.Contains("Player", InfoAt(InMethod("oth|er.Heal(1);")));
    }

    [Fact]
    public void Hovering_text_keywords_or_numbers_shows_nothing()
    {
        Assert.Null(InfoAt(InMethod("string s = \"hea|lth\";")));
        Assert.Null(InfoAt(InMethod("ret|urn;")));
        Assert.Null(InfoAt(InMethod("int a = 12|3;")));
    }
}
