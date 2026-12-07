using System.Buffers.Binary;
using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class CodeReferencesTests
{
    private const ulong Base = 0x100000;
    private const ulong Slot = 0x102010;

    private static bool Any(params uint[] words)
    {
        var code = new byte[words.Length * 4];
        for (int i = 0; i < words.Length; i++) BinaryPrimitives.WriteUInt32LittleEndian(code.AsSpan(i * 4), words[i]);
        return new CodeReferences(new[] { Slot }, target => target == 0x101000).AnyIn(code, Base);
    }

    [Fact]
    public void FindsCall() => Assert.True(Any(A64.Nop, 0x940003FF));

    [Fact]
    public void FindsTailCall() => Assert.True(Any(0x14000400));

    [Fact]
    public void IgnoresOtherCall() => Assert.False(Any(0x94000401));

    [Fact]
    public void FindsSlotLoad() => Assert.True(Any(0xD0000000, 0xF9400800));

    [Fact]
    public void FindsSlotAddress() => Assert.True(Any(0xD0000000, 0x91004000));

    [Fact]
    public void FindsSlotLoadFarFromItsPage() =>
        Assert.True(Any(Enumerable.Repeat(A64.Nop, 50).Prepend(0xD0000008u).Append(0xF9400D01u).Append(0xF9400900u).ToArray()));

    [Fact]
    public void IgnoresOtherSlotOnTheSamePage() => Assert.False(Any(0xD0000000, 0xF9400C00));

    [Fact]
    public void IgnoresSameOffsetOnAnotherPage() => Assert.False(Any(0xB0000000, 0xF9400800));

    [Fact]
    public void FindsRelocationsThatPointAtASlot()
    {
        var table = new RelocationTable(new ulong[] { 0x10, 0x20, 0x30 }, new ulong[] { Slot, 5, Slot });
        Assert.Equal(new ulong[] { 0x10, 0x30 }, table.SlotsOf(new HashSet<ulong> { Slot }));
    }

    [Theory]
    [InlineData("Application.Quit", true)]
    [InlineData("/system/xbin/su", true)]
    [InlineData("com.topjohnwu.magisk", true)]
    [InlineData("https://discord.com/api/webhooks/1", true)]
    [InlineData("Nox", true)]
    [InlineData("/support", false)]
    [InlineData("Equinox", false)]
    [InlineData("Player.Update", false)]
    public void PicksTriggers(string text, bool expected) => Assert.Equal(expected, AntiCheatCandidates.IsTrigger(text));
}
