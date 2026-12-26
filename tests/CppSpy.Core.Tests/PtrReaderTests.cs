using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class PtrReaderTests
{
    private static PtrReader Reader(IReadOnlyList<Section> sections, IReadOnlyList<Segment> segments) => new(new BinaryImage
    {
        Path = "libil2cpp.so",
        Sections = sections,
        Segments = segments,
        Imports = Array.Empty<Symbol>(),
        Exports = Array.Empty<Symbol>(),
        Raw = new byte[0x100],
    });

    [Fact]
    public void ExecutableSectionCountsAsCode()
    {
        var reader = Reader([new Section(".text", 0x1000, 0, 0x100, "PROGBITS", "AX"), new Section(".data", 0x2000, 0, 0x100, "PROGBITS", "WA")], Array.Empty<Segment>());

        Assert.True(reader.IsExecutable(0x1080));
        Assert.False(reader.IsExecutable(0x2080));
        Assert.False(reader.IsExecutable(0x1100));
    }

    [Fact]
    public void ExecutableLoadSegmentCountsAsCodeWithoutSections()
    {
        var reader = Reader(Array.Empty<Section>(), [new Segment("LOAD", 0x1000, 0, 0x80, 0x100, "RX"), new Segment("LOAD", 0x2000, 0, 0x100, 0x100, "RW")]);

        Assert.True(reader.IsExecutable(0x10F0));
        Assert.False(reader.IsExecutable(0x2000));
    }
}
