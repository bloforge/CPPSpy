using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class FieldLockRewriteTests
{
    private const uint Nop = 0xD503201F;

    [Fact]
    public void StaticLoadAtFieldOffsetBecomesMoveOfTheLockedValue()
    {
        var read = FieldLock.ReadEncoder(Et.Boolean, "true").Value!;
        var patch = FieldLock.Rewrite(0x1000, 0xB9401001, 0x10, read);
        Assert.NotNull(patch);
        Assert.Equal(0x52800021u, BitConverter.ToUInt32(patch!.Bytes));
        Assert.False(patch.IsWrite);
    }

    [Fact]
    public void StaticLoadAtOffsetZeroIsRewritten()
    {
        var read = FieldLock.ReadEncoder(Et.I8, "1").Value!;
        var patch = FieldLock.Rewrite(0x1000, 0xF9400102, 0, read);
        Assert.NotNull(patch);
        Assert.Equal(0xD2800022u, BitConverter.ToUInt32(patch!.Bytes));
    }

    [Fact]
    public void StaticStoreAtFieldOffsetBecomesNop()
    {
        var read = FieldLock.ReadEncoder(Et.Boolean, "true").Value!;
        var patch = FieldLock.Rewrite(0x1000, 0xB9001001, 0x10, read);
        Assert.NotNull(patch);
        Assert.Equal(Nop, BitConverter.ToUInt32(patch!.Bytes));
        Assert.True(patch.IsWrite);
    }

    [Fact]
    public void AccessAtAnotherOffsetIsLeftAlone()
    {
        var read = FieldLock.ReadEncoder(Et.Boolean, "true").Value!;
        Assert.Null(FieldLock.Rewrite(0x1000, 0xB9401801, 0x10, read));
    }

    [Fact]
    public void LoadThatTheLockValueCannotReplaceIsLeftAlone()
    {
        var read = FieldLock.ReadEncoder(Et.R4, "0.5").Value!;
        Assert.Null(FieldLock.Rewrite(0x1000, 0xB9401001, 0x10, read));
    }
}
