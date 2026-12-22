using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptChangesTests
{
    private const string Recovered = """
        namespace Game
        {
            public class Player
            {
                public void Tick()
                {
                    int x = 1;
                }

                public int Score(int bonus)
                {
                    return bonus;
                }
            }
        }
        """;

    [Fact]
    public void AnIdenticalSourceChangesNothing() =>
        Assert.Empty(ScriptChanges.Changed(Recovered, Recovered));

    [Fact]
    public void AWhitespaceOnlyEditIsNotAChange() =>
        Assert.Empty(ScriptChanges.Changed(Recovered.Replace("int x = 1;", "int   x=1 ;"), Recovered));

    [Fact]
    public void AChangedBodyIsReportedByTypeNameAndParameterCount()
    {
        string source = Recovered.Replace("int x = 1;", "int x = 2;");

        var changed = ScriptChanges.Changed(source, Recovered);

        Assert.Equal(new[] { ScriptChanges.Key("Player", "Tick", 0) }, changed);
    }

    [Fact]
    public void AMethodMissingFromTheRecoveredSourceIsReported()
    {
        string source = Recovered.Replace("public int Score(int bonus)", "public void Jump() { }\n\n        public int Score(int bonus)");

        var changed = ScriptChanges.Changed(source, Recovered);

        Assert.Contains(ScriptChanges.Key("Player", "Jump", 0), changed);
    }

    [Fact]
    public void AnOverloadIsComparedOnItsOwnParameterCount()
    {
        string source = Recovered.Replace("return bonus;", "return bonus + 1;");

        var changed = ScriptChanges.Changed(source, Recovered);

        Assert.Equal(new[] { ScriptChanges.Key("Player", "Score", 1) }, changed);
    }

    [Fact]
    public void AMethodBackToTheRecoveredTextIsUnchanged()
    {
        string source = Recovered.Replace("int x = 1;", "int x = 2;");

        var unchanged = ScriptChanges.Unchanged(source, Recovered);

        Assert.Contains(ScriptChanges.Key("Player", "Score", 1), unchanged);
        Assert.DoesNotContain(ScriptChanges.Key("Player", "Tick", 0), unchanged);
    }

    [Fact]
    public void ReducingAnUnchangedSourceBlanksEveryMember()
    {
        string reduced = ScriptChanges.Reduce(Recovered, Recovered);

        Assert.Equal("namespaceGame{}", Compact(reduced));
    }

    [Fact]
    public void ReducingKeepsLengthAndLineBreaks()
    {
        string source = Recovered.Replace("int x = 1;", "int x = 2;");

        string reduced = ScriptChanges.Reduce(source, Recovered);

        Assert.Equal(source.Length, reduced.Length);
        Assert.Equal(source.Split('\n').Length, reduced.Split('\n').Length);
    }

    [Fact]
    public void ReducingKeepsOnlyTheChangedMethod()
    {
        string source = Recovered.Replace("int x = 1;", "int x = 2;");

        string reduced = ScriptChanges.Reduce(source, Recovered);

        Assert.Contains("int x = 2;", reduced);
        Assert.DoesNotContain("Score", reduced);
        Assert.Contains("public class Player", reduced);
    }

    [Fact]
    public void ReducingIgnoresWhitespaceEdits()
    {
        string source = Recovered.Replace("int x = 1;", "int   x=1 ;");

        Assert.Equal("namespaceGame{}", Compact(ScriptChanges.Reduce(source, Recovered)));
    }

    [Fact]
    public void ReducingTellsOverloadsWithTheSameCountApart()
    {
        string recovered = Recovered.Replace("public int Score(int bonus)", "public float Score(float bonus)\n        {\n            return bonus;\n        }\n\n        public int Score(int bonus)");
        string source = recovered.Replace("public float Score(float bonus)\n        {\n            return bonus;", "public float Score(float bonus)\n        {\n            return bonus * 2f;");

        string reduced = ScriptChanges.Reduce(source, recovered);

        Assert.Contains("bonus * 2f", reduced);
        Assert.DoesNotContain("int Score", reduced);
    }

    [Fact]
    public void ReducingKeepsANewMethod()
    {
        string source = Recovered.Replace("public int Score(int bonus)", "public void Jump() { }\n\n        public int Score(int bonus)");

        string reduced = ScriptChanges.Reduce(source, Recovered);

        Assert.Contains("public void Jump() { }", reduced);
        Assert.DoesNotContain("Score", reduced);
    }

    [Fact]
    public void ReducingBlanksUnchangedFieldsPropertiesAndNestedTypes()
    {
        string recovered = "namespace Game { public class Player { public int hp = 3; public int Hp { get { return hp; } } public class Inner { public void Run() { int a = 1; } public void Stop() { } } public enum Kind { A, B } } }";
        string source = recovered.Replace("int a = 1;", "int a = 2;");

        string reduced = ScriptChanges.Reduce(source, recovered);

        Assert.Equal("namespaceGame{publicclassPlayer{publicclassInner{publicvoidRun(){inta=2;}}}}", Compact(reduced));
    }

    [Fact]
    public void ReducingTreatsLineEndingsAsWhitespace()
    {
        string source = Recovered.ReplaceLineEndings("\r\n");

        Assert.Equal("namespaceGame{}", Compact(ScriptChanges.Reduce(source, Recovered.ReplaceLineEndings("\n"))));
    }

    private static string Compact(string text) => new(text.Where(character => !char.IsWhiteSpace(character)).ToArray());
}
