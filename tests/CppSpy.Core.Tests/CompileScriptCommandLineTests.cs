using CppSpy.Core.Cli;
using CppSpy.Core.Scripting.Syntax;

namespace CppSpy.Core.Tests;

public class CompileScriptCommandLineTests
{
    private static Result<CliRequest> Parse(params string[] args) => CommandLine.Parse(args);

    [Fact]
    public void CompileScriptReadsInputScriptAndMetadata()
    {
        var request = Parse("compile-script", "game.apk", "hook.cs", "--metadata", "meta.dat").Value!;

        Assert.Equal(CliMode.CompileScript, request.Mode);
        Assert.Equal(new CompileScriptOptions("game.apk", "meta.dat", "hook.cs"), request.CompileScript);
    }

    [Fact]
    public void CompileScriptWithoutMetadataLeavesItEmpty() => Assert.Null(Parse("compile-script", "lib.so", "hook.cs").Value!.CompileScript!.Metadata);

    [Fact]
    public void CompileScriptWithoutInputFails() => Assert.Equal("missing input file", Parse("compile-script").Error);

    [Fact]
    public void CompileScriptWithoutScriptFails() => Assert.Equal("missing script file", Parse("compile-script", "lib.so").Error);

    [Fact]
    public void CompileScriptWithASecondScriptFails() => Assert.Equal("unexpected argument b.cs", Parse("compile-script", "a.so", "a.cs", "b.cs").Error);

    [Fact]
    public void CompileScriptRejectsRunOnlyOptions() => Assert.Equal("unknown option --out", Parse("compile-script", "a.so", "a.cs", "--out", "out").Error);

    [Fact]
    public void DiagnosticLinesGiveLineAndColumnOfEachDiagnostic()
    {
        const string source = "class A\n{\n    void M() { x(); }\n}";
        var diagnostics = new[]
        {
            new Diagnostic(DiagnosticSeverity.Error, "unknown-name", "name x is not defined", new TextSpan(source.IndexOf('x'), 1)),
            new Diagnostic(DiagnosticSeverity.Warning, "unsupported", "placeholder", new TextSpan(0, 5)),
        };

        var lines = CompileScriptRunner.DiagnosticLines("hook.cs", source, diagnostics);

        Assert.Equal(["hook.cs:3:16: error unknown-name: name x is not defined", "hook.cs:1:1: warning unsupported: placeholder"], lines);
    }

    [Theory]
    [InlineData(1, "method", "1 method")]
    [InlineData(0, "method", "0 methods")]
    [InlineData(1, "class", "1 class")]
    [InlineData(3, "class", "3 classes")]
    public void CountsReadAsPlainWords(int count, string noun, string expected) => Assert.Equal(expected, CompileScriptRunner.Count(count, noun));
}
