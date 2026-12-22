using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Scripting.Binding;
using CppSpy.Core.Scripting.Patching;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class ScriptCompilerRecoveredTests
{
    private static readonly string Recovered = """
        namespace Game
        {
            public class Player
            {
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

    private static (Il2CppProgram Program, int Tick, int ScoreInt, int ScoreFloat) Program()
    {
        var fixture = new BindingFixture();
        int tick = fixture.Method(fixture.Player, "Tick", fixture.Void);
        int scoreInt = fixture.Method(fixture.Player, "Score", fixture.Int, parameters: ("bonus", fixture.Int));
        int scoreFloat = fixture.Method(fixture.Player, "Score", fixture.Float, parameters: ("bonus", fixture.Float));
        return (fixture.Build(), tick, scoreInt, scoreFloat);
    }

    private static CompiledScript Compile(Il2CppProgram program, string source)
    {
        var compiled = ScriptCompiler.Compile(program, program.Image, source, new ScriptCompileOptions { Recovered = Recovered });
        Assert.True(compiled.IsOk, compiled.Error);
        return compiled.Value!;
    }

    private static string Messages(CompiledScript script) => string.Join("; ", script.Diagnostics.Select(diagnostic => diagnostic.Message));

    [Fact]
    public void AnUnchangedClassHasNoDiagnosticsAndNoMethods()
    {
        var (program, _, _, _) = Program();

        var script = Compile(program, Recovered);

        Assert.Empty(script.Diagnostics);
        Assert.Empty(script.Methods);
    }

    [Fact]
    public void WithoutTheBaselineTheUnchangedClassReportsErrors()
    {
        var (program, _, _, _) = Program();

        var compiled = ScriptCompiler.Compile(program, program.Image, Recovered);

        Assert.True(compiled.Value!.HasErrors);
    }

    [Fact]
    public void OneChangedMethodCompilesAlone()
    {
        var (program, _, scoreInt, _) = Program();

        var script = Compile(program, Recovered.Replace("public int Score(int bonus)\n        {\n            return bonus;", "public int Score(int bonus)\n        {\n            return bonus + 1;"));

        Assert.False(script.HasErrors, Messages(script));
        Assert.Equal(new ExistingMethodTarget(scoreInt), Assert.Single(script.Methods).Target);
    }

    [Fact]
    public void AChangedMethodCallingAnUnchangedOneBindsToTheGameMethod()
    {
        var (program, tick, scoreInt, _) = Program();

        string source = Recovered.Replace("public int Score(int bonus)\n        {\n            return bonus;", "public int Score(int bonus)\n        {\n            Tick();\n            return bonus;");

        var bound = Binder.Bind(SyntaxTree.Parse(ScriptChanges.Reduce(source, Recovered)), new ScriptSymbols(program), new BindOptions());

        Assert.Empty(bound.Diagnostics);
        var method = Assert.Single(bound.Methods);
        Assert.Equal(new ExistingMethodTarget(scoreInt), method.Target);
        var call = Assert.IsType<BoundCall>(Assert.IsType<BoundExpressionStatement>(method.Body.Statements[0]).Expression);
        Assert.Equal(tick, call.Method.MethodIndex);
    }

    [Fact]
    public void OverloadsWithTheSameParameterCountAreToldApart()
    {
        var (program, _, _, scoreFloat) = Program();

        var script = Compile(program, Recovered.Replace("public float Score(float bonus)\n        {\n            return bonus;", "public float Score(float bonus)\n        {\n            return bonus * 2f;"));

        Assert.False(script.HasErrors, Messages(script));
        Assert.Equal(new ExistingMethodTarget(scoreFloat), Assert.Single(script.Methods).Target);
    }

    [Fact]
    public void ErrorsInAChangedMethodKeepTheirEditorPosition()
    {
        var (program, _, _, _) = Program();
        string source = Recovered.Replace("return bonus;\n        }\n\n        public float", "return Unknown;\n        }\n\n        public float");

        var script = Compile(program, source);

        var error = script.Diagnostics.First();
        Assert.Equal(source.IndexOf("Unknown", StringComparison.Ordinal), error.Span.Start);
    }

    [Fact]
    public void AParseErrorInAChangedMethodIsReported()
    {
        var (program, _, _, _) = Program();

        var script = Compile(program, Recovered.Replace("return bonus;\n        }\n\n        public float", "return bonus\n        }\n\n        public float"));

        Assert.True(script.HasErrors);
        Assert.Empty(script.Methods);
    }

    [Fact]
    public void AnEmitErrorPointsAtItsMethod()
    {
        var (program, _, _, _) = Program();
        string source = Recovered.Replace("public int Score(int bonus)\n        {\n            return bonus;", "public int Score(int bonus)\n        {\n            Tick();\n            return bonus;");

        var script = Compile(program, source);

        var error = Assert.Single(script.Diagnostics);
        Assert.Equal("emit", error.Code);
        Assert.Equal(source.IndexOf("public int Score", StringComparison.Ordinal), error.Span.Start);
    }

    [Fact]
    public void ChangedAndUnchangedMethodsAreReportedByMethodIndex()
    {
        var (program, tick, scoreInt, scoreFloat) = Program();
        string source = Recovered.Replace("public float Score(float bonus)\n        {\n            return bonus;", "public float Score(float bonus)\n        {\n            return bonus * 2f;");

        var (changed, unchanged) = ScriptChanges.Methods(program, source, Recovered);

        Assert.Equal(new[] { scoreFloat }, changed);
        Assert.Equal(new[] { tick, scoreInt }, unchanged.Order());
    }
}
