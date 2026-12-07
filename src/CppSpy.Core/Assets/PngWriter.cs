using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace CppSpy.Core.Assets;

internal static class PngWriter
{
    private const int MaxRawBytes = 1 << 30;
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static Result<byte[]> Encode(int width, int height, byte[] rgba)
    {
        if (width < 1 || height < 1) return Result<byte[]>.Fail("image size is not valid");
        long rowBytes = 1 + (long)width * 4;
        long raw = rowBytes * height;
        if (raw > MaxRawBytes || rgba.Length < (long)width * height * 4)
            return Result<byte[]>.Fail("image is too large to write as png");

        var scanlines = new byte[raw];
        for (int y = 0; y < height; y++)
            Array.Copy(rgba, (long)y * width * 4, scanlines, y * rowBytes + 1, width * 4);

        var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Optimal, leaveOpen: true))
            zlib.Write(scanlines);

        var output = new MemoryStream();
        output.Write(Signature);
        WriteChunk(output, "IHDR", Header(width, height));
        WriteChunk(output, "IDAT", compressed.ToArray());
        WriteChunk(output, "IEND", []);
        return Result<byte[]>.Ok(output.ToArray());
    }

    internal static uint Crc32(ReadOnlySpan<byte> data)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte value in data) crc = CrcTable[(crc ^ value) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFF;
    }

    private static byte[] Header(int width, int height)
    {
        var header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(0, 4), width);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4, 4), height);
        header[8] = 8;
        header[9] = 6;
        return header;
    }

    private static void WriteChunk(Stream output, string type, byte[] data)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(length, (uint)data.Length);
        output.Write(length);
        byte[] typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        var checkedBytes = new byte[typeBytes.Length + data.Length];
        typeBytes.CopyTo(checkedBytes, 0);
        data.CopyTo(checkedBytes, typeBytes.Length);
        Span<byte> crc = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(checkedBytes));
        output.Write(crc);
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
