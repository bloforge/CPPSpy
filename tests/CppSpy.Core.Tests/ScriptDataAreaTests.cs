using System.Text;
using CppSpy.Core.Scripting.Patching;

namespace CppSpy.Core.Tests;

public class ScriptDataAreaTests
{
    private const ulong Base = 0x9000;

    [Fact]
    public void TheFirstEntryIsAtTheBaseAddress()
    {
        var area = new ScriptDataArea(Base, 256);

        Assert.Equal(Base, area.Add(new byte[8], 8));
    }

    [Fact]
    public void EachEntryIsAlignedAndPlacedAfterThePrevious()
    {
        var area = new ScriptDataArea(Base, 256);

        area.Add([1, 2, 3], 1);
        ulong aligned = area.Add(new byte[8], 8);

        Assert.Equal(Base + 8, aligned);
        Assert.Equal(16, area.ToArray().Length);
    }

    [Fact]
    public void IdenticalTextsAreSharedWithinOneScript()
    {
        var area = new ScriptDataArea(Base, 256);
        byte[] text = Encoding.UTF8.GetBytes("hello\0");

        ulong first = area.Add(text, 1);
        ulong second = area.Add(Encoding.UTF8.GetBytes("hello\0"), 1);

        Assert.Equal(first, second);
        Assert.Equal(text.Length, area.ToArray().Length);
    }

    [Fact]
    public void ZeroFilledCachesAreNeverShared()
    {
        var area = new ScriptDataArea(Base, 256);

        ulong first = area.Add(new byte[8], 8);
        ulong second = area.Add(new byte[8], 8);

        Assert.NotEqual(first, second);
    }

    [Fact]
    public void AnEntryThatDoesNotFitSetsOverflow()
    {
        var area = new ScriptDataArea(Base, 16);

        area.Add(new byte[8], 8);
        area.Add(new byte[16], 8);

        Assert.True(area.Overflow);
    }

    [Fact]
    public void ANewAreaHasNoBytesAndNoOverflow()
    {
        var area = new ScriptDataArea(Base, 16);

        Assert.Empty(area.ToArray());
        Assert.False(area.Overflow);
    }
}
