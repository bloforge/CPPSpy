using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class ClassLayoutProbeTests
{
    private const uint Ret = 0xD65F03C0;
    private const uint Bti = 0xD503245F;

    [Fact]
    public void ReadsStaticFieldsOffsetFromLoadOfX0()
    {
        Assert.Equal(0x98, ClassLayoutProbe.StaticFieldsOffset(new uint[] { 0xF9404C00, Ret }));
    }

    [Fact]
    public void SkipsLeadingBranchTargetIdentification()
    {
        Assert.Equal(0xB8, ClassLayoutProbe.StaticFieldsOffset(new uint[] { Bti, 0xF9405C00, Ret }));
    }

    [Fact]
    public void RefusesLoadThroughAnotherRegister()
    {
        Assert.Null(ClassLayoutProbe.StaticFieldsOffset(new uint[] { 0xF9404C20, Ret }));
    }

    [Fact]
    public void RefusesLoadNotFollowedByReturn()
    {
        Assert.Null(ClassLayoutProbe.StaticFieldsOffset(new uint[] { 0xF9404C00, 0xD503201F }));
    }

    [Fact]
    public void RefusesFunctionWithoutLoad()
    {
        Assert.Null(ClassLayoutProbe.StaticFieldsOffset(new uint[] { 0xAA0003E0, Ret }));
    }
}
