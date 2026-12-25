using CppSpy.Core.Cli;

namespace CppSpy.Core.Tests;

public class InfoFindCommandLineTests
{
    private static Result<CliRequest> Parse(params string[] args) => CommandLine.Parse(args);

    [Fact]
    public void InfoReadsInputAndMetadata()
    {
        var request = Parse("info", "game.apk", "--metadata", "meta.dat").Value!;

        Assert.Equal(CliMode.Info, request.Mode);
        Assert.Equal(new InfoOptions("game.apk", "meta.dat"), request.Info);
    }

    [Fact]
    public void InfoWithoutMetadataLeavesItEmpty() => Assert.Null(Parse("info", "lib.so").Value!.Info!.Metadata);

    [Fact]
    public void InfoWithoutInputFails() => Assert.Equal("missing input file", Parse("info").Error);

    [Fact]
    public void InfoWithASecondFileFails() => Assert.Equal("unexpected argument b.so", Parse("info", "a.so", "b.so").Error);

    [Fact]
    public void InfoRejectsDumpOptions() => Assert.Equal("unknown option --out", Parse("info", "a.so", "--out", "out").Error);

    [Fact]
    public void FindReadsEveryOption()
    {
        var request = Parse("find", "game.apk", "get_Is*", "--metadata", "meta.dat", "--kind", "method").Value!;

        Assert.Equal(CliMode.Find, request.Mode);
        Assert.Equal(new FindOptions("game.apk", "meta.dat", "get_Is*", "method"), request.Find);
    }

    [Fact]
    public void FindSearchesEveryKindByDefault() => Assert.Null(Parse("find", "lib.so", "Player").Value!.Find!.Kind);

    [Fact]
    public void FindWithoutPatternFails() => Assert.Equal("missing pattern", Parse("find", "lib.so").Error);

    [Fact]
    public void FindWithoutInputFails() => Assert.Equal("missing input file", Parse("find", "--kind", "type").Error);

    [Fact]
    public void FindWithAnUnknownKindFails() => Assert.Equal("unknown kind property; use type, method, field, string", Parse("find", "lib.so", "Player", "--kind", "property").Error);

    [Fact]
    public void FindWithAMissingKindValueFails() => Assert.Equal("missing value for --kind", Parse("find", "lib.so", "Player", "--kind").Error);

    [Fact]
    public void FindWithAPatternOfOnlyWildcardsFails() => Assert.Equal("the pattern needs at least one letter or digit", Parse("find", "lib.so", "*").Error);

    [Fact]
    public void FindWithAThirdArgumentFails() => Assert.Equal("unexpected argument extra", Parse("find", "lib.so", "Player", "extra").Error);
}
