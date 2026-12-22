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

    [Fact]
    public void Overload_with_the_same_parameter_count_is_kept_apart()
    {
        string edited = Recovered.Replace("public float Score(float bonus)\n        {\n            return bonus;", "public float Score(float bonus)\n        {\n            return bonus * 2f;", StringComparison.Ordinal);
        string restored = ScriptRestore.Restore(ScriptChanges.Reduce(edited, Recovered), Recovered);

        Assert.Equal(edited, restored);
        Assert.Contains("return bonus;", restored, StringComparison.Ordinal);
    }

    [Fact]
    public void New_method_is_inserted_before_the_class_closes()
    {
        string edited = Recovered.Replace("            return bonus;\n        }\n    }", "            return bonus;\n        }\n\n        public void Jump()\n        {\n        }\n    }", StringComparison.Ordinal);
        string restored = ScriptRestore.Restore(ScriptChanges.Reduce(edited, Recovered), Recovered);

        Assert.Contains("        public void Jump()\n        {\n        }\n    }\n}", restored, StringComparison.Ordinal);
        Assert.Contains("Missing();", restored, StringComparison.Ordinal);
    }

    [Fact]
    public void Full_saved_text_restores_to_itself()
    {
        string edited = Recovered.Replace("Missing();", "Hits++;", StringComparison.Ordinal);

        Assert.Equal(edited, ScriptRestore.Restore(edited, Recovered));
    }

    [Fact]
    public void Collapsed_hook_file_text_restores_the_changed_method()
    {
        const string saved = "namespace Game\n{\n    public class Player\n    {\n        public void Tick()\n        {\n            Hits++;\n        }\n    }\n}\n";
        string restored = ScriptRestore.Restore(saved, Recovered);

        Assert.Equal(Recovered.Replace("Missing();", "Hits++;", StringComparison.Ordinal), restored);
    }

    [Fact]
    public void New_method_keeps_crlf_line_endings_of_the_recovered_text()
    {
        string recovered = Recovered.Replace("\n", "\r\n", StringComparison.Ordinal);
        string saved = "namespace Game\n{\n    public class Player\n    {\n        public void Jump()\n        {\n        }\n    }\n}\n";
        string restored = ScriptRestore.Restore(saved, recovered);

        Assert.EndsWith("        }\r\n        public void Jump()\r\n        {\r\n        }\r\n    }\r\n}", restored, StringComparison.Ordinal);
    }
}
