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
}
