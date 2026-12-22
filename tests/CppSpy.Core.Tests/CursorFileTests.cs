using System.Buffers.Binary;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class CursorFileTests
{
    private static readonly byte[] TwoByTwo = { 1, 2, 3, 255, 4, 5, 6, 0, 7, 8, 9, 128, 10, 11, 12, 255 };

    [Fact]
    public void The_header_holds_the_size_and_the_hot_spot()
    {
        byte[] file = CursorFile.Write(2, 2, 1, 0, TwoByTwo).Unwrap();

        Assert.Equal(2, BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(2)));
        Assert.Equal(new byte[] { 2, 2 }, file[6..8]);
        Assert.Equal(1, BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(10)));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(12)));
        Assert.Equal(file.Length - 22, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(14)));
        Assert.Equal(4, BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(30)));
    }

    [Fact]
    public void Rows_are_stored_bottom_up_with_a_mask_for_empty_pixels()
    {
        byte[] file = CursorFile.Write(2, 2, 0, 0, TwoByTwo).Unwrap();

        Assert.Equal(TwoByTwo[8..].Concat(TwoByTwo[..8]), file[62..78]);
        Assert.Equal(new byte[] { 0, 0, 0, 0, 0x40, 0, 0, 0 }, file[78..]);
    }

    [Theory]
    [InlineData(0, 2, 0, 0)]
    [InlineData(257, 2, 0, 0)]
    [InlineData(2, 2, 2, 0)]
    [InlineData(2, 1, 0, 0)]
    public void Bad_input_is_refused(int width, int height, int hotX, int hotY)
    {
        Assert.False(CursorFile.Write(width, height, hotX, hotY, TwoByTwo).IsOk);
    }
}
