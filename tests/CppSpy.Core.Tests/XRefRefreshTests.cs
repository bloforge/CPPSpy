using System.Buffers.Binary;
using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class XRefRefreshTests
{
    private const ulong Base = 0x100000;
    private const int Words = 4096;

    private static BinaryImage Image()
    {
        var raw = new byte[Words * 4];
        var random = new Random(3);
        for (int i = 0; i < Words; i++)
        {
            uint word = i % 5 == 0 ? 0x94000000u | (uint)random.Next(64) : i % 7 == 0 ? 0x14000000u | (uint)random.Next(32) : 0xD503201F;
            BinaryPrimitives.WriteUInt32LittleEndian(raw.AsSpan(i * 4), word);
        }
        var image = new BinaryImage
        {
            Path = "libil2cpp.so",
            Sections = new[] { new Section(".text", Base, 0, (ulong)raw.Length, "PROGBITS", "AX") },
            Segments = new[] { new Segment("LOAD", Base, 0, (ulong)raw.Length, (ulong)raw.Length, "RX") },
            Imports = Array.Empty<Symbol>(),
            Exports = Array.Empty<Symbol>(),
            Raw = raw,
        };
        for (int i = 0; i < Words / 16; i++) image.Functions.Add(new Function { Addr = Base + (ulong)i * 64, Size = i % 10 == 3 ? 96UL : 64UL, Name = $"f{i}" });
        image.XRefs = XRefBuilder.Build(image);
        return image;
    }

    private static List<XRef> Sorted(IEnumerable<XRef> references) =>
        references.OrderBy(x => x.Src).ThenBy(x => x.Dst).ThenBy(x => x.Kind).ToList();

    private static void AssertSame(BinaryImage image, XRefIndex actual)
    {
        var expected = XRefBuilder.Build(image);
        Assert.Equal(Sorted(expected.FromRange(0, ulong.MaxValue)), Sorted(actual.FromRange(0, ulong.MaxValue)));
        for (int i = 0; i < Words + 64; i++)
            Assert.Equal(Sorted(expected.To(Base + (ulong)i * 4)), Sorted(actual.To(Base + (ulong)i * 4)));
    }

    [Fact]
    public void RefreshAfterPatchesMatchesAFullBuild()
    {
        var image = Image();
        foreach (int word in new[] { 0, 51, 57, 900, 901, 4095 })
            Assert.True(Patcher.Apply(image, word * 4, new byte[] { 0x03, 0, 0, 0x94 }).IsOk);

        image.XRefs = XRefBuilder.Refresh(image);

        AssertSame(image, image.XRefs);
    }

    [Fact]
    public void RefreshAfterARevertMatchesAFullBuild()
    {
        var image = Image();
        var patch = Patcher.Apply(image, 400, new byte[] { 0x03, 0, 0, 0x94 }).Value!;
        image.XRefs = XRefBuilder.Refresh(image);
        Assert.True(Patcher.Revert(image, patch).IsOk);
        image.XRefs = XRefBuilder.Refresh(image);

        AssertSame(image, image.XRefs);
    }

    [Fact]
    public void NothingChangesWithoutPatches()
    {
        var image = Image();

        Assert.Same(image.XRefs, XRefBuilder.Refresh(image));
    }
}
