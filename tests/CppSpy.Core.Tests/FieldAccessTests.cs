using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class FieldAccessTests
{
    [Fact]
    public void DecodesScaledLoad()
    {
        var access = FieldLock.Decode(0xB9401001);
        Assert.NotNull(access);
        Assert.Equal(0x10, access!.Value.Offset);
        Assert.False(access.Value.IsStore);
        Assert.Equal(1, access.Value.Register);
        Assert.False(access.Value.Wide);
    }

    [Fact]
    public void DecodesScaledStore()
    {
        var access = FieldLock.Decode(0xF9000E62);
        Assert.Equal(0x18, access!.Value.Offset);
        Assert.True(access.Value.IsStore);
        Assert.True(access.Value.Wide);
    }

    [Fact]
    public void DecodesUnscaledLoadWithNegativeOffset()
    {
        Assert.Equal(-4, FieldLock.Decode(0xB85FC003)!.Value.Offset);
    }

    [Fact]
    public void IgnoresStackAccesses() => Assert.Null(FieldLock.Decode(0xF94007E0));

    [Fact]
    public void IgnoresOtherInstructions() => Assert.Null(FieldLock.Decode(0xD503201F));
}
