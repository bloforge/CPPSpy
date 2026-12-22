using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptRestoreTests
{
    private static readonly string Recovered = """
        namespace Game
        {
            public class Player
            {
                public int Hits;

                public void Tick()
                {
                    Missing();
                }

                public int Score(int bonus)
                {
                    return bonus;
                }

                public float Score(float bonus)
                {
                    return bonus;
                }
            }
        }
        """.ReplaceLineEndings("\n");

    [Fact]
    public void Unchanged_reduced_text_restores_the_recovered_text()
    {
        string reduced = ScriptChanges.Reduce(Recovered, Recovered);

        Assert.Equal(Recovered, ScriptRestore.Restore(reduced, Recovered));
    }

    [Fact]
    public void Changed_method_in_reduced_text_replaces_only_that_method()
    {
        string edited = Recovered.Replace("return bonus;\n        }\n\n        public float", "return bonus + 1;\n        }\n\n        public float", StringComparison.Ordinal);
        string reduced = ScriptChanges.Reduce(edited, Recovered);

        Assert.Equal(edited, ScriptRestore.Restore(reduced, Recovered));
    }
}
