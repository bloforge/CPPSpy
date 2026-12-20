using CppSpy.Core;

namespace CppSpy.Core.Tests;

public class ElfGotSymbolTests
{
    private const ulong DefinedAddress = 0x27D14E0, Slot = 0x635FA40;

    private static readonly List<ElfLoader.RawSym> Symbols =
    [
        new("", 0, 0, 0, 0, 0),
        new("__cxa_end_catch", 2, 1, 14, DefinedAddress, 260),
        new("memcpy", 2, 1, 0, 0, 0),
    ];

    [Fact]
    public void JumpSlotToDefinedSymbolNamesTheGotSlot()
    {
        var (imports, _, _, gotSlots) = ElfLoader.BuildSymbols(Symbols, [], new Dictionary<ushort, string>(), new Dictionary<ulong, int> { [Slot] = 1 });

        Assert.True(gotSlots.TryGetValue(Slot, out var symbol));
        Assert.Equal("__cxa_end_catch", symbol!.Name);
        Assert.Equal(DefinedAddress, symbol.Addr);
        Assert.DoesNotContain(imports, import => import.Name == "__cxa_end_catch");
    }

    [Fact]
    public void JumpSlotToUndefinedSymbolStaysAnImport()
    {
        var (imports, _, _, gotSlots) = ElfLoader.BuildSymbols(Symbols, [], new Dictionary<ushort, string>(), new Dictionary<ulong, int> { [Slot] = 2 });

        Assert.Single(imports);
        Assert.Equal("memcpy", imports[0].Name);
        Assert.Equal("memcpy", gotSlots[Slot].Name);
        Assert.Equal(0UL, gotSlots[Slot].Addr);
    }
}
