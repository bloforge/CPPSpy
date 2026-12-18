using CppSpy.Core;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class XRefFilterTests
{
    private static readonly XRef[] References =
    {
        new(0x1000, 0x2000, XRefKind.Call),
        new(0x1004, 0x1020, XRefKind.Jump),
        new(0x1008, 0x3000, XRefKind.Data),
        new(0x100C, 0x2000, XRefKind.Call),
    };

    [Fact]
    public void KeepReturnsEveryReferenceWhenAllKindsAreSelected()
    {
        var kept = XRefFilter.Keep(References, new HashSet<XRefKind> { XRefKind.Call, XRefKind.Jump, XRefKind.Data });

        Assert.Equal(References, kept);
    }

    [Fact]
    public void KeepDropsReferencesOfUnselectedKinds()
    {
        var kept = XRefFilter.Keep(References, new HashSet<XRefKind> { XRefKind.Call });

        Assert.Equal(new[] { References[0], References[3] }, kept);
    }

    [Fact]
    public void KeepReturnsNothingWhenNoKindIsSelected()
    {
        Assert.Empty(XRefFilter.Keep(References, new HashSet<XRefKind>()));
    }

    [Fact]
    public void KeepPreservesOrder()
    {
        var kept = XRefFilter.Keep(References, new HashSet<XRefKind> { XRefKind.Data, XRefKind.Jump });

        Assert.Equal(new[] { References[1], References[2] }, kept);
    }
}
