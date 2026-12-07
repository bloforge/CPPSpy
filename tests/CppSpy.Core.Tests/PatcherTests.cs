using CppSpy.Core.Analysis;

namespace CppSpy.Core.Tests;

public class PatcherTests
{
    private static readonly byte[] First = { 0xA1, 0xA2, 0xA3, 0xA4 };

    private static BinaryImage Image(byte[] raw) => new()
    {
        Path = "libil2cpp.so",
        Sections = Array.Empty<Section>(),
        Segments = new[] { new Segment("LOAD", 0x1000, 0, (ulong)raw.Length, (ulong)raw.Length, "RX") },
        Imports = Array.Empty<Symbol>(),
        Exports = Array.Empty<Symbol>(),
        Raw = (byte[])raw.Clone(),
    };

    private static byte[] Original() => Enumerable.Range(0, 16).Select(i => (byte)(0x10 + i)).ToArray();

    private static byte[] Fill(int length) => Enumerable.Repeat((byte)0xEE, length).ToArray();

    [Theory]
    [InlineData(4, 8)]
    [InlineData(6, 2)]
    [InlineData(2, 4)]
    [InlineData(7, 4)]
    [InlineData(3, 10)]
    public void AnOverlapWithAnExistingPatchIsRefusedAndWritesNothing(int offset, int length)
    {
        var image = Image(Original());
        Assert.True(Patcher.Apply(image, 4, First).IsOk);
        var before = image.Raw.ToArray();

        Assert.False(Patcher.Apply(image, offset, Fill(length)).IsOk);

        Assert.Equal(before, image.Raw);
        Assert.Equal(4, Assert.Single(image.Patches).Offset);
    }

    [Theory]
    [InlineData(0, 4)]
    [InlineData(8, 4)]
    public void APatchNextToAnExistingOneIsAccepted(int offset, int length)
    {
        var image = Image(Original());
        Assert.True(Patcher.Apply(image, 4, First).IsOk);

        Assert.True(Patcher.Apply(image, offset, Fill(length)).IsOk);

        Assert.Equal(2, image.Patches.Count);
    }

    [Fact]
    public void RePatchingTheSameRangeKeepsTheFileBytesAsTheOriginal()
    {
        var raw = Original();
        var image = Image(raw);
        Assert.True(Patcher.Apply(image, 4, First).IsOk);
        var second = new byte[] { 0xC1, 0xC2, 0xC3, 0xC4 };

        Assert.True(Patcher.Apply(image, 4, second).IsOk);

        var patch = Assert.Single(image.Patches);
        Assert.Equal(second, patch.Replacement);
        Assert.Equal(raw[4..8], patch.Original);
        Assert.True(Patcher.Revert(image, patch).IsOk);
        Assert.Equal(raw, image.Raw);
    }

    [Fact]
    public void RevertingAPatchAfterARefusedOverlapRestoresTheFile()
    {
        var raw = Original();
        var image = Image(raw);
        var applied = Patcher.Apply(image, 4, First).Value!;
        Assert.False(Patcher.Apply(image, 6, new byte[] { 0xB1, 0xB2, 0xB3, 0xB4 }).IsOk);

        Assert.True(Patcher.Revert(image, applied).IsOk);

        Assert.Equal(raw, image.Raw);
        Assert.Empty(image.Patches);
    }

    [Fact]
    public void AnAssemblyPatchThatOverlapsAnExistingOneIsRefused()
    {
        var image = Image(Original());
        Assert.True(Patcher.Apply(image, 4, First).IsOk);

        Assert.False(Patcher.PatchAssembly(image, 0x1000 + 6, "nop").IsOk);

        Assert.Equal(4, Assert.Single(image.Patches).Offset);
    }

    [Fact]
    public void RevertingOneOfTwoPatchesRestoresOnlyItsBytes()
    {
        var raw = Original();
        var image = Image(raw);
        Assert.True(Patcher.Apply(image, 4, First).IsOk);
        var second = new byte[] { 0xC1, 0xC2, 0xC3, 0xC4 };
        Assert.True(Patcher.Apply(image, 12, second).IsOk);

        Assert.True(Patcher.Revert(image, image.Patches.Single(patch => patch.Offset == 4)).IsOk);

        var kept = Assert.Single(image.Patches);
        Assert.Equal(12, kept.Offset);
        Assert.Equal(raw[4..8], image.Raw[4..8]);
        Assert.Equal(second, image.Raw[12..16]);
    }
}
