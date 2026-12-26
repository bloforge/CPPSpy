using CppSpy.Core.Cli;

namespace CppSpy.Core.Tests;

public class CommandLineTests
{
    private static Result<CliRequest> Parse(params string[] args) => CommandLine.Parse(args);

    [Fact]
    public void NoArgumentsStartsTheApp()
    {
        Assert.Equal(CliMode.Gui, Parse().Value!.Mode);
    }

    [Fact]
    public void JustAFilePathStartsTheApp()
    {
        Assert.Equal(CliMode.Gui, Parse("C:/games/game.apk").Value!.Mode);
    }

    [Fact]
    public void HelpAndVersionAreRecognised()
    {
        Assert.Equal(CliMode.Help, Parse("--help").Value!.Mode);
        Assert.Equal(CliMode.Version, Parse("--version").Value!.Mode);
    }

    [Fact]
    public void DumpReadsEveryOption()
    {
        var request = Parse("dump", "game.apk", "--metadata", "meta.dat", "--out", "out", "--formats", "cs,dlls,strings", "--force").Value!;

        Assert.Equal(CliMode.Dump, request.Mode);
        var options = request.Dump!;
        Assert.Equal("game.apk", options.Input);
        Assert.Equal("meta.dat", options.Metadata);
        Assert.Equal("out", options.Output);
        Assert.Equal(["cs", "dlls", "strings"], options.Formats);
        Assert.True(options.Force);
    }

    [Fact]
    public void DumpUsesTheDefaultFormatsWhenNoneAreGiven()
    {
        var options = Parse("dump", "lib.so", "--out", "out").Value!.Dump!;

        Assert.Equal(["cs", "header", "strings"], options.Formats);
        Assert.Null(options.Metadata);
        Assert.False(options.Force);
    }

    [Fact]
    public void FormatListIsTrimmedAndDeduplicated()
    {
        var options = Parse("dump", "lib.so", "--out", "out", "--formats", " cs , cs,dlls").Value!.Dump!;

        Assert.Equal(["cs", "dlls"], options.Formats);
    }

    [Fact]
    public void UnknownFormatFails()
    {
        var result = Parse("dump", "lib.so", "--out", "out", "--formats", "cs,pdf");

        Assert.False(result.IsOk);
        Assert.Equal("unknown format pdf; use cs, header, dlls, strings", result.Error);
    }

    [Fact]
    public void MissingValueFails()
    {
        var result = Parse("dump", "lib.so", "--out");

        Assert.False(result.IsOk);
        Assert.Equal("missing value for --out", result.Error);
    }

    [Fact]
    public void OptionFollowedByAnotherOptionIsAMissingValue()
    {
        var result = Parse("dump", "lib.so", "--out", "--force");

        Assert.Equal("missing value for --out", result.Error);
    }

    [Fact]
    public void MissingOutputFolderFails()
    {
        var result = Parse("dump", "lib.so");

        Assert.False(result.IsOk);
        Assert.Equal("missing --out folder", result.Error);
    }

    [Fact]
    public void MissingInputFails()
    {
        var result = Parse("dump", "--out", "out");

        Assert.Equal("missing input file", result.Error);
    }

    [Fact]
    public void UnknownOptionFails()
    {
        var result = Parse("dump", "lib.so", "--out", "out", "--fast");

        Assert.Equal("unknown option --fast", result.Error);
    }

    [Fact]
    public void SecondPositionalArgumentFails()
    {
        var result = Parse("dump", "a.apk", "b.apk", "--out", "out");

        Assert.Equal("unexpected argument b.apk", result.Error);
    }

    [Fact]
    public void UnknownCommandWithOptionsFails()
    {
        var result = Parse("--bogus", "a.apk");

        Assert.Equal("unknown command --bogus; run CppSpy.exe --help", result.Error);
    }

    [Fact]
    public void OptionGivenTwiceFails()
    {
        Assert.Equal("--out given twice", Parse("dump", "lib.so", "--out", "a", "--out", "b").Error);
        Assert.Equal("--metadata given twice", Parse("info", "lib.so", "--metadata", "a.dat", "--metadata", "b.dat").Error);
    }

    [Fact]
    public void HelpAfterACommandShowsHelp()
    {
        Assert.Equal(CliMode.Help, Parse("dump", "--help").Value!.Mode);
        Assert.Equal(CliMode.Help, Parse("find", "lib.so", "-h").Value!.Mode);
    }

    [Fact]
    public void OptionValuesCanFollowAnEqualsSign()
    {
        var options = Parse("dump", "game.apk", "--out=out folder", "--formats=cs,dlls", "--metadata=a=b.dat").Value!.Dump!;

        Assert.Equal("out folder", options.Output);
        Assert.Equal(["cs", "dlls"], options.Formats);
        Assert.Equal("a=b.dat", options.Metadata);
    }

    [Fact]
    public void AnEmptyValueAfterAnEqualsSignFails() => Assert.Equal("missing value for --out", Parse("dump", "game.apk", "--out=").Error);

    [Fact]
    public void AnOptionGivenWithAndWithoutAnEqualsSignFails() => Assert.Equal("--out given twice", Parse("dump", "game.apk", "--out", "a", "--out=b").Error);

    [Fact]
    public void AnUnknownOptionWithAnEqualsSignFails() => Assert.Equal("unknown option --fast=1", Parse("dump", "game.apk", "--out", "a", "--fast=1").Error);

    [Fact]
    public void AMistypedCommandSuggestsTheClosestOne()
    {
        Assert.Equal("unknown command dumpp; did you mean dump? run CppSpy.exe --help", Parse("dumpp", "game.apk", "--out", "out").Error);
        Assert.Equal("unknown command save-ap; did you mean save-apk? run CppSpy.exe --help", Parse("save-ap", "game.apk").Error);
    }

    [Fact]
    public void AMistypedOptionSuggestsTheClosestOne()
    {
        Assert.Equal("unknown option --froce; did you mean --force?", Parse("dump", "game.apk", "--out", "out", "--froce").Error);
        Assert.Equal("unknown option --metdata; did you mean --metadata?", Parse("info", "lib.so", "--metdata", "a.dat").Error);
    }
}
