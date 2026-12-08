using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class TgaWriterTests
{
    [Fact]
    public void WritesAnUncompressedTruecolorHeader()
    {
        var file = TgaWriter.Encode([1, 2, 3, 4, 5, 6, 7, 8], 2, 1).Value!;
        Assert.Equal([0, 0, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 0, 1, 0, 32, 0x28], file[..18]);
    }

    [Fact]
    public void StoresPixelsAsBlueGreenRedAlpha()
    {
        var file = TgaWriter.Encode([1, 2, 3, 4, 5, 6, 7, 8], 2, 1).Value!;
        Assert.Equal([3, 2, 1, 4, 7, 6, 5, 8], file[18..]);
    }

    [Fact]
    public void WritesTwoByteSizesLittleEndian()
    {
        var rgba = new byte[300 * 2 * 4];
        var file = TgaWriter.Encode(rgba, 300, 2).Value!;
        Assert.Equal([44, 1, 2, 0], file[12..16]);
        Assert.Equal(18 + rgba.Length, file.Length);
    }

    [Fact]
    public void RejectsPixelsThatDoNotMatchTheSize()
    {
        Assert.False(TgaWriter.Encode([1, 2, 3, 4], 2, 1).IsOk);
    }

    [Fact]
    public void RejectsEmptySizes()
    {
        Assert.False(TgaWriter.Encode([], 0, 0).IsOk);
    }
}
