using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class FieldPairTests
{
    [Theory]
    [InlineData(0x29020801u, 0x10, 0xB9001402u)]
    [InlineData(0x29020801u, 0x14, 0xB9001001u)]
    [InlineData(0xA93F0861u, -16, 0xF81F8062u)]
    public void KeepsTheOtherRegisterOfAPairStore(uint word, int fieldOffset, uint expected)
    {
        Assert.Equal(expected, FieldLock.PairStoreWithout(word, fieldOffset));
    }

    [Fact]
    public void IgnoresPairStoreAtOtherOffset() => Assert.Null(FieldLock.PairStoreWithout(0x29020801, 0x20));

    [Fact]
    public void IgnoresStackPairs() => Assert.Null(FieldLock.PairStoreWithout(0xA90153F3, 0x10));

    [Fact]
    public void IgnoresPreIndexedPairs() => Assert.Null(FieldLock.PairStoreWithout(0xA9BF7BFD, -16));
}
