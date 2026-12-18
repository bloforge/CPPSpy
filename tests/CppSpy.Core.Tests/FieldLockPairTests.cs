using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class FieldLockPairTests
{
    [Fact]
    public void PairLoadOfTheFieldSlotIsCounted() => Assert.True(FieldLock.IsPairLoadAt(0xA9410801, 16));

    [Fact]
    public void PairLoadOfTheSecondSlotIsCounted() => Assert.True(FieldLock.IsPairLoadAt(0xA9410801, 24));

    [Fact]
    public void PairLoadOfAnotherOffsetIsNotCounted() => Assert.False(FieldLock.IsPairLoadAt(0xA9410801, 8));

    [Fact]
    public void PairStoreIsNotCountedAsALoad() => Assert.False(FieldLock.IsPairLoadAt(0xA9010801, 16));

    [Fact]
    public void WordPairLoadUsesFourByteSlots() => Assert.True(FieldLock.IsPairLoadAt(0x29410801, 8));

    [Fact]
    public void PairLoadIsNotRewritten() => Assert.Null(FieldLock.Rewrite(0x1000, 0xA9410801, 16, FieldLock.ReadEncoder(Et.Boolean, "true").Value!));
}
