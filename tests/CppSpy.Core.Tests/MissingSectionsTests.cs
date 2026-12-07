using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class MissingSectionsTests
{
    private static readonly Segment Data = new("LOAD", 0x10000, 0, 0x1000, 0x1000, "RW");

    private static List<Section> Fill(byte[] raw, Segment segment, params Section[] sections)
    {
        var list = sections.ToList();
        ElfLoader.AddMissingSections(raw, list, new List<Segment> { segment });
        return list;
    }

    private static Section Section(string name, ulong offset, ulong size) => new(name, 0x10000 + offset, offset, size, "PROGBITS", "AW");

    [Fact]
    public void FillsTheGapsAroundLeftoverSections()
    {
        var sections = Fill(new byte[0x1000], Data, Section(".dynamic", 0x800, 0x100));
        Assert.Contains(sections, s => s is { Addr: 0x10000, Offset: 0, Size: 0x800, Flags: "AW" });
        Assert.Contains(sections, s => s is { Addr: 0x10900, Offset: 0x900, Size: 0x700 });
        Assert.Equal(3, sections.Count);
    }

    [Fact]
    public void CoversTheWholeSegmentWithoutSections() => Assert.Equal(0x1000ul, Assert.Single(Fill(new byte[0x1000], Data)).Size);

    [Fact]
    public void LeavesACompleteTableAlone() => Assert.Single(Fill(new byte[0x1000], Data, Section(".data", 0x10, 0xF00)));

    [Fact]
    public void NamesEncryptedData()
    {
        var raw = new byte[1 << 21];
        new Random(1).NextBytes(raw);
        var section = Assert.Single(Fill(raw, new Segment("LOAD", 0x10000, 0, (ulong)raw.Length, (ulong)raw.Length, "RW")));
        Assert.StartsWith(EncryptedData.SectionName, section.Name);
    }

    [Fact]
    public void PlainDataIsNotEncrypted() => Assert.False(EncryptedData.Looks(new byte[1 << 21]));
}
