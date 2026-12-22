using System.Buffers.Binary;

namespace CppSpy.Core.Assets;

public static class CursorFile
{
    public const int MaxSize = 256;
    private const int HeaderSize = 22, InfoSize = 40;
    private const ushort CursorType = 2, BitsPerPixel = 32;

    public static Result<byte[]> Write(int width, int height, int hotX, int hotY, ReadOnlySpan<byte> bgra)
    {
        if (width is < 1 or > MaxSize || height is < 1 or > MaxSize) return Result<byte[]>.Fail($"a cursor can be at most {MaxSize} pixels wide and high");
        if (bgra.Length != width * height * 4) return Result<byte[]>.Fail("the pixel data does not match the size");
        if (hotX < 0 || hotX >= width || hotY < 0 || hotY >= height) return Result<byte[]>.Fail("the hot spot is outside the picture");
        int maskStride = (width + 31) / 32 * 4, imageSize = InfoSize + bgra.Length + maskStride * height;
        byte[] file = new byte[HeaderSize + imageSize];
        var span = file.AsSpan();
        BinaryPrimitives.WriteUInt16LittleEndian(span[2..], CursorType);
        BinaryPrimitives.WriteUInt16LittleEndian(span[4..], 1);
        span[6] = (byte)width;
        span[7] = (byte)height;
        BinaryPrimitives.WriteUInt16LittleEndian(span[10..], (ushort)hotX);
        BinaryPrimitives.WriteUInt16LittleEndian(span[12..], (ushort)hotY);
        BinaryPrimitives.WriteInt32LittleEndian(span[14..], imageSize);
        BinaryPrimitives.WriteInt32LittleEndian(span[18..], HeaderSize);
        WriteInfo(span[HeaderSize..], width, height, imageSize - InfoSize);
        WritePixels(span[(HeaderSize + InfoSize)..], width, height, maskStride, bgra);
        return Result<byte[]>.Ok(file);
    }

    private static void WriteInfo(Span<byte> info, int width, int height, int size)
    {
        BinaryPrimitives.WriteInt32LittleEndian(info, InfoSize);
        BinaryPrimitives.WriteInt32LittleEndian(info[4..], width);
        BinaryPrimitives.WriteInt32LittleEndian(info[8..], height * 2);
        BinaryPrimitives.WriteUInt16LittleEndian(info[12..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(info[14..], BitsPerPixel);
        BinaryPrimitives.WriteInt32LittleEndian(info[20..], size);
    }

    private static void WritePixels(Span<byte> body, int width, int height, int maskStride, ReadOnlySpan<byte> bgra)
    {
        var mask = body[bgra.Length..];
        for (int y = 0; y < height; y++)
        {
            int row = height - 1 - y;
            bgra.Slice(y * width * 4, width * 4).CopyTo(body[(row * width * 4)..]);
            for (int x = 0; x < width; x++)
                if (bgra[(y * width + x) * 4 + 3] == 0) mask[row * maskStride + x / 8] |= (byte)(0x80 >> (x % 8));
        }
    }
}
