using CppSpy.Core.Cli;

namespace CppSpy.Core.Tests;

public class SaveApkCommandLineTests
{
    private static Result<CliRequest> Parse(params string[] args) => CommandLine.Parse(args);

    [Fact]
    public void SaveApkReadsInputOutputLibraryAndMetadata()
    {
        var request = Parse("save-apk", "game.apk", "--out", "new.apk", "--library", "libil2cpp.so", "--metadata", "global-metadata.dat").Value!;

        Assert.Equal(CliMode.SaveApk, request.Mode);
        Assert.Equal(new SaveApkOptions("game.apk", "new.apk", "libil2cpp.so", "global-metadata.dat"), request.SaveApk);
    }

    [Fact]
    public void SaveApkWithoutReplacementsLeavesThemEmpty()
    {
        var options = Parse("save-apk", "game.apk", "--out", "new.apk").Value!.SaveApk!;
        Assert.Null(options.Library);
        Assert.Null(options.Metadata);
    }

    [Fact]
    public void SaveApkWithoutInputFails() => Assert.Equal("missing input file", Parse("save-apk", "--out", "new.apk").Error);

    [Fact]
    public void SaveApkWithoutOutFails() => Assert.Equal("missing --out file", Parse("save-apk", "game.apk").Error);

    [Fact]
    public void SaveApkWithASecondInputFails() => Assert.Equal("unexpected argument b.apk", Parse("save-apk", "a.apk", "b.apk", "--out", "new.apk").Error);

    [Fact]
    public void SaveApkRejectsDumpOptions() => Assert.Equal("unknown option --force", Parse("save-apk", "a.apk", "--out", "new.apk", "--force").Error);

    [Fact]
    public void SaveApkOverTheInputFails() => Assert.Equal("--out must be a different file from the input", Parse("save-apk", "game.apk", "--out", "./GAME.apk").Error);
}
