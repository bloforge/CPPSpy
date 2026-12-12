using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class RegistrationTableTests
{
    private const ulong Data = 0x1000;
    private const ulong Bss = 0x2000;

    [Fact]
    public void TableStoredInTheFileIsAccepted() =>
        Assert.True(RegistrationFinder.HoldsTable(Reader(), Data + 8, 16));

    [Fact]
    public void ZeroFilledTableIsAccepted() =>
        Assert.True(RegistrationFinder.HoldsTable(Reader(), Bss + 0x10, 8));

    [Fact]
    public void TableThatRunsPastTheZeroFilledSectionIsRefused() =>
        Assert.False(RegistrationFinder.HoldsTable(Reader(), Bss + 0xF8, 16));

    [Fact]
    public void TableOutsideEverySectionIsRefused() =>
        Assert.False(RegistrationFinder.HoldsTable(Reader(), 0x5000, 8));

    private static PtrReader Reader() => Reader(new byte[0x40]);

    private static PtrReader Reader(byte[] raw)
    {
        return new PtrReader(new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = new[]
            {
                new Section(".data", Data, 0, (ulong)raw.Length, "PROGBITS", "WA"),
                new Section(".bss", Bss, (ulong)raw.Length, 0x100, "NOBITS", "WA"),
            },
            Segments = new[] { new Segment("LOAD", Data, 0, (ulong)raw.Length, 0x1100, "RW") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
            Functions = new List<Function>(),
        });
    }
}
