using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class EnumFlagNamesTests
{
    private static readonly (string Name, long Bits)[] Flags =
    [
        ("DontValidateIndices", 1),
        ("DontResetBoneBounds", 2),
        ("DontNotifyMeshUsers", 4),
        ("DontRecalculateBounds", 8),
        ("DontValidateLodRanges", 16),
    ];

    [Fact]
    public void NamesEveryBitOfACombination() =>
        Assert.Equal(
            new[] { "DontValidateIndices", "DontResetBoneBounds", "DontNotifyMeshUsers", "DontRecalculateBounds" },
            Constants.FlagNames(15, Flags));

    [Fact]
    public void NamesTwoBitsOfACombination() =>
        Assert.Equal(new[] { "DontValidateIndices", "DontRecalculateBounds" }, Constants.FlagNames(9, Flags));

    [Fact]
    public void RefusesAValueWithABitWithoutAName() =>
        Assert.Null(Constants.FlagNames(33, Flags));

    [Fact]
    public void RefusesASingleBit() =>
        Assert.Null(Constants.FlagNames(16, Flags));

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    public void RefusesZeroAndNegativeValues(long value) =>
        Assert.Null(Constants.FlagNames(value, Flags));

    [Fact]
    public void SkipsCompositeMembers() =>
        Assert.Equal(
            new[] { "A", "B" },
            Constants.FlagNames(3, new[] { ("Mask", 3L), ("A", 1L), ("B", 2L) }));

    [Fact]
    public void UsesOneNameForAnAlias() =>
        Assert.Equal(new[] { "A", "B" }, Constants.FlagNames(3, new[] { ("A", 1L), ("Alias", 1L), ("B", 2L) }));
}
