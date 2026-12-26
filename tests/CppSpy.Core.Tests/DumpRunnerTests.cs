using CppSpy.Core.Cli;

namespace CppSpy.Core.Tests;

public class DumpRunnerTests
{
    [Fact]
    public void PicksTheArm64Il2CppLibrary() =>
        Assert.Equal("lib/arm64-v8a/libil2cpp.so", DumpRunner.PickLibrary(["lib/arm64-v8a/libunity.so", "lib/x86_64/libil2cpp.so", "lib/arm64-v8a/libil2cpp.so"]));

    [Fact]
    public void FallsBackToAnotherAbi() => Assert.Equal("lib/x86_64/libil2cpp.so", DumpRunner.PickLibrary(["lib/x86_64/libil2cpp.so"]));

    [Fact]
    public void PicksNothingWithoutAnIl2CppLibrary() => Assert.Null(DumpRunner.PickLibrary(["lib/arm64-v8a/libmain.so"]));

    [Fact]
    public async Task RefusesAFileAsTheOutFolder()
    {
        string file = Path.GetTempFileName();
        try
        {
            var error = new StringWriter();
            int code = await DumpRunner.RunAsync(new DumpOptions("missing.so", null, file, ["cs"], false), TextWriter.Null, error);

            Assert.Equal(1, code);
            Assert.EndsWith("is a file; --out needs a folder", error.ToString().TrimEnd());
        }
        finally
        {
            File.Delete(file);
        }
    }
}
