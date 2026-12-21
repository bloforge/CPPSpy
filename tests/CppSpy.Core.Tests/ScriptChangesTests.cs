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
}
