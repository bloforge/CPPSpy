using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CallAndCallbackTests
{
    [Fact]
    public void RecognizesCallToTarget() => Assert.True(CallBlock.IsCallTo(0x94000400, 0x1000, 0x2000));

    [Fact]
    public void IgnoresCallToOtherTarget() => Assert.False(CallBlock.IsCallTo(0x94000400, 0x1000, 0x2004));

    [Fact]
    public void IgnoresPlainBranch() => Assert.False(CallBlock.IsCallTo(0x14000400, 0x1000, 0x2000));

    [Fact]
    public void RecognizesTailCallToTarget() => Assert.True(CallBlock.IsTailCallTo(0x14000040, 0x1000, 0x1100));

    [Fact]
    public void RecognizesBackwardTailCallToTarget() => Assert.True(CallBlock.IsTailCallTo(0x17FFFFFF, 0x1000, 0xFFC));

    [Fact]
    public void IgnoresTailCallToOtherTarget() => Assert.False(CallBlock.IsTailCallTo(0x14000040, 0x1000, 0x1104));

    [Fact]
    public void IgnoresCallAsTailCall() => Assert.False(CallBlock.IsTailCallTo(0x94000040, 0x1000, 0x1100));

    [Fact]
    public void ReturnWordIsRetX30() => Assert.Equal(0xD65F03C0u, CallBlock.Ret);

    [Fact]
    public void ParsesCallbackList()
    {
        var names = UnityCallbacks.Parse("Update, FixedUpdate\nOnGUI");
        Assert.True(names.IsOk, names.Error);
        Assert.Equal("FixedUpdate, OnGUI, Update", UnityCallbacks.Normalize(names.Value!));
    }

    [Fact]
    public void RefusesUnknownCallback()
    {
        var names = UnityCallbacks.Parse("Update, Tick");
        Assert.False(names.IsOk);
        Assert.Contains("Tick", names.Error);
    }

    [Fact]
    public void RefusesEmptyList() => Assert.False(UnityCallbacks.Parse("  ").IsOk);

    [Fact]
    public void PerFrameDefaultIsValid() => Assert.True(UnityCallbacks.Parse(UnityCallbacks.PerFrame).IsOk);
}
