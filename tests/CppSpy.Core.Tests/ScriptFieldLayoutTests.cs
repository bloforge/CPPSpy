using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptFieldLayoutTests
{
    [Fact]
    public void FieldsStartAfterAnObjectParentAndAlignToTheirSize()
    {
        var (offsets, size) = ScriptFieldLayout.Place(0x10, [(4, 4), (8, 8)]);

        Assert.Equal(new[] { 0x10, 0x18 }, offsets);
        Assert.Equal(0x20u, size);
    }

    [Fact]
    public void AByteFieldIsPackedBeforeAnIntField()
    {
        var (offsets, size) = ScriptFieldLayout.Place(0x10, [(1, 1), (4, 4)]);

        Assert.Equal(new[] { 0x10, 0x14 }, offsets);
        Assert.Equal(0x18u, size);
    }

    [Fact]
    public void AParentSizeIsRoundedUpToEightBeforeTheFirstField()
    {
        var (offsets, _) = ScriptFieldLayout.Place(0x2C, [(4, 4)]);

        Assert.Equal(new[] { 0x30 }, offsets);
    }

    [Fact]
    public void AClassWithNoFieldsKeepsTheObjectHeaderSize()
    {
        var (offsets, size) = ScriptFieldLayout.Place(0x10, []);

        Assert.Empty(offsets);
        Assert.Equal(0x10u, size);
    }
}
