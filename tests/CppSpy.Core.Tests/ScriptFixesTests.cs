using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Fixes;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class ScriptFixesTests
{
    private static ScriptSymbols Symbols()
    {
        var fixture = new BindingFixture();
        int transform = fixture.Class("UnityEngine", "Transform", fixture.SystemObject);
        int getter = fixture.Method(transform, "get_position", fixture.ClassOf(fixture.Vector3));
        int setter = fixture.Method(transform, "set_position", fixture.Void, parameters: ("value", fixture.ClassOf(fixture.Vector3)));
        fixture.Property(transform, "position", getter, setter);
        fixture.Field(fixture.Player, "health", fixture.Int);
        fixture.Field(fixture.Player, "speed", fixture.Float);
        fixture.Field(fixture.Player, "alive", fixture.Bool);
        fixture.Field(fixture.Player, "title", fixture.String);
        fixture.Field(fixture.Player, "body", fixture.ClassOf(transform));
        fixture.Method(fixture.Player, "Heal", fixture.Void, parameters: ("amount", fixture.Int));
        fixture.Method(fixture.Player, "Stop", fixture.Void);
        fixture.Method(fixture.Player, "Spawn", fixture.Void, isStatic: true);
        fixture.Method(fixture.SystemInt32, "ToString", fixture.String, isVirtual: true);
        fixture.Method(fixture.SystemString, "Concat", fixture.String, isStatic: true, parameters: [("a", fixture.String), ("b", fixture.String)]);
        fixture.Method(fixture.SystemObject, "ToString", fixture.String, isVirtual: true);
        return fixture.Symbols();
    }

    private static ScriptFixes Fixes(ScriptSymbols symbols) => new(symbols, text =>
    {
        var tree = SyntaxTree.Parse(text);
        return tree.Diagnostics.Count > 0 ? tree.Diagnostics : Binder.Bind(tree, symbols, new BindOptions()).Diagnostics;
    });

    private static string Source(string body, string usings = "using UnityEngine; ") => $"{usings}public class Fresh : Game.Player {{ public void Run() {{ {body} }} }}";

    private static (IReadOnlyList<ScriptFix> Fixes, string Text) Find(string source)
    {
        var symbols = Symbols();
        var tree = SyntaxTree.Parse(source);
        var error = (tree.Diagnostics.Count > 0 ? tree.Diagnostics : Binder.Bind(tree, symbols, new BindOptions()).Diagnostics)[0];
        return (Fixes(symbols).Find(source, error), source);
    }

    [Theory]
    [InlineData("heatlh = 3;", "health = 3;")]
    [InlineData("Health = 3;", "health = 3;")]
    [InlineData("this.heal(3);", "this.Heal(3);")]
    [InlineData("Stp();", "Stop();")]
    [InlineData("alive = True;", "alive = true;")]
    [InlineData("speed = 1.5;", "speed = 1.5f;")]
    [InlineData("speed = speed * 0.5;", "speed = speed * 0.5f;")]
    [InlineData("health = 3", "health = 3;")]
    [InlineData("Heal(3;", "Heal(3);")]
    [InlineData("Stop;", "Stop();")]
    [InlineData("Stop", "Stop();")]
    [InlineData("Stp", "Stop();")]
    [InlineData("health == 3;", "health = 3;")]
    [InlineData("title = health;", "title = \"\" + health;")]
    [InlineData("title = \u201Chi\u201D;", "title = \"hi\";")]
    [InlineData("title = 'hello';", "title = \"hello\";")]
    [InlineData("var v = Vector3();", "var v = new Vector3();")]
    [InlineData("body.position.x = 5f;", "var position = body.position; position.x = 5f; body.position = position;")]
    [InlineData("If (alive) { Stop(); }", "if (alive) { Stop(); }")]
    [InlineData("switch (health) { case 1: Stop(); case 2: break; }", "switch (health) { case 1: Stop(); break; case 2: break; }")]
    [InlineData("var v = Vector3;", "var v = new Vector3();")]
    [InlineData("if (alive) break;", "if (alive) return;")]
    [InlineData("decimal d = 1;", "double d = 1;")]
    [InlineData("title = \"C:\\games\";", "title = \"C:\\\\games\";")]
    [InlineData("Heal(amount: 3);", "Heal(3);")]
    [InlineData("Heal(in health);", "Heal(health);")]
    [InlineData("Int x = 3;", "int x = 3;")]
    public void The_first_fix_repairs_a_common_mistake(string broken, string repaired)
    {
        var (fixes, text) = Find(Source(broken));

        Assert.NotEmpty(fixes);
        Assert.Equal(Source(repaired), fixes[0].ApplyTo(text).ReplaceLineEndings(" "));
    }

    [Theory]
    [InlineData("score = 3;", "create a new variable called score", "var score = 3;")]
    [InlineData("Heal();", "add the missing values: 0", "Heal(0);")]
    [InlineData("Heal(1, 2);", "remove the extra values", "Heal(1);")]
    [InlineData("int a = 1; int a = 2;", "change the a you already have", "int a = 1; a = 2;")]
    [InlineData("return 3;", "return without a value", "return;")]
    [InlineData("this.Spawn();", "call it on the class: Player.Spawn", "Game.Player.Spawn();")]
    [InlineData("if (health) { }", "check that it is not 0: != 0", "if (health != 0) { }")]
    [InlineData("if (!health) { }", "check that it is 0: == 0", "if (health == 0) { }")]
    [InlineData("if (!body) { }", "check that it is empty: == null", "if (body == null) { }")]
    [InlineData("health = speed;", "treat it as int", "health = (int)speed;")]
    public void A_fix_is_offered_by_name(string broken, string title, string repaired)
    {
        var (fixes, text) = Find(Source(broken));

        var fix = Assert.Single(fixes, fix => fix.Title == title);
        Assert.Equal(Source(repaired), fix.ApplyTo(text));
    }

    [Fact]
    public void A_missing_quote_is_added_before_the_semicolon()
    {
        var (fixes, text) = Find(Source("title = \"hi;\n"));

        Assert.Equal(Source("title = \"hi\";\n"), fixes[0].ApplyTo(text));
    }

    [Fact]
    public void A_missing_using_is_added()
    {
        var (fixes, text) = Find(Source("Vector3 v = new Vector3();", usings: ""));

        Assert.Equal("add using UnityEngine; so Vector3 is found", fixes[0].Title);
        Assert.StartsWith("using UnityEngine;\npublic class", fixes[0].ApplyTo(text), StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_return_is_added_at_the_end()
    {
        var (fixes, text) = Find("public class Fresh\n{\n    public int Read()\n    {\n    }\n}\n");

        Assert.Equal("public class Fresh\n{\n    public int Read()\n    {\n        return default;\n    }\n}\n", fixes[0].ApplyTo(text));
    }

    [Fact]
    public void A_missing_method_can_be_created()
    {
        var (fixes, text) = Find("public class Fresh\n{\n    public void Run()\n    {\n        Explode();\n    }\n}\n");

        var fix = Assert.Single(fixes, fix => fix.Title == "create an empty method called Explode");
        Assert.Empty(Fixes(Symbols()).Find(fix.ApplyTo(text), new Diagnostic(DiagnosticSeverity.Error, "CS0000", "", new TextSpan(1, 1))));
        Assert.Contains("    public void Explode()\n    {\n    }\n}", fix.ApplyTo(text), StringComparison.Ordinal);
    }

    [Fact]
    public void A_method_without_a_body_gets_an_empty_one()
    {
        var (fixes, text) = Find("public class Fresh { public void Run(); }");

        Assert.Equal("public class Fresh { public void Run() { } }", fixes[0].ApplyTo(text));
    }

    [Fact]
    public void An_open_comment_is_closed_on_its_line()
    {
        string text = "public class Fresh\n{\n    /* note\n    public void Run() { }\n}\n";
        var error = SyntaxTree.Parse(text).Diagnostics.First(diagnostic => diagnostic.Code == "SYN004");

        var fix = Assert.Single(Fixes(Symbols()).Find(text, error));
        Assert.Equal("public class Fresh\n{\n    /* note */\n    public void Run() { }\n}\n", fix.ApplyTo(text));
    }

    [Fact]
    public void A_half_typed_name_is_not_turned_into_a_call() => Assert.Empty(Find(Source("Zeb")).Fixes);

    [Fact]
    public void A_name_with_nothing_close_gets_no_guess()
    {
        Assert.DoesNotContain(Find(Source("Zebra.Jump();")).Fixes, fix => fix.Title.StartsWith("did you mean", StringComparison.Ordinal));
    }

    [Fact]
    public void Fix_all_repairs_every_clear_mistake()
    {
        var (text, count) = Fixes(Symbols()).FixAll(Source("heatlh = 3; speed = 1.5; Stp(); this.heal(4)"), null);

        Assert.Equal(5, count);
        Assert.Equal(Source("health = 3; speed = 1.5f; Stop(); this.Heal(4);"), text);
    }

    [Fact]
    public void Fix_all_leaves_unclear_mistakes_alone()
    {
        string source = Source("score = 3;");

        Assert.Equal((source, 0), Fixes(Symbols()).FixAll(source, null));
    }

    [Theory]
    [InlineData("transfrom", "transform", 10)]
    [InlineData("Transform", "transform", 0)]
    [InlineData("Pho", "Photon", 43)]
    [InlineData("health", "health", null)]
    [InlineData("cat", "dog", null)]
    public void Names_are_scored_by_likeness(string typed, string name, int? score) => Assert.Equal(score, NameDistance.Score(typed, name));
}
