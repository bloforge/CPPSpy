using CppSpy.Core.Cli;

namespace CppSpy.Core.Tests;

public class RunScriptCommandLineTests
{
    private static Result<CliRequest> Parse(params string[] args) => CommandLine.Parse(args);

    [Fact]
    public void RunReadsInputScriptAndMetadata()
    {
        var request = Parse("run", "game.apk", "scan.csx", "--metadata", "meta.dat").Value!;

        Assert.Equal(CliMode.RunScript, request.Mode);
        Assert.Equal(new RunScriptOptions("game.apk", "meta.dat", "scan.csx"), request.RunScript);
    }

    [Fact]
    public void RunWithoutMetadataLeavesItEmpty() => Assert.Null(Parse("run", "lib.so", "scan.csx").Value!.RunScript!.Metadata);

    [Fact]
    public void RunWithoutInputFails() => Assert.Equal("missing input file", Parse("run").Error);

    [Fact]
    public void RunWithoutScriptFails() => Assert.Equal("missing script file", Parse("run", "lib.so").Error);

    [Fact]
    public void RunWithASecondScriptFails() => Assert.Equal("unexpected argument b.csx", Parse("run", "a.so", "a.csx", "b.csx").Error);

    [Fact]
    public void RunRejectsDumpOptions() => Assert.Equal("unknown option --out", Parse("run", "a.so", "a.csx", "--out", "out").Error);
}
