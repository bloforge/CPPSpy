using System.Buffers.Binary;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class CrunchTests
{
    private static byte[] ValidHeader()
    {
        var data = new byte[96];
        data[0] = 0x48;
        data[1] = 0x78;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(2), 74);
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(6), 96);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(12), 4);
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(14), 4);
        data[16] = 1;
        data[17] = 1;
        data[18] = 0;
        BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(65), 22);
        data[67] = 0;
        data[68] = 0;
        data[69] = 74;
        BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(70), 74);
        return data;
    }

    [Fact]
    public void CanonicalCodesDecodeInLengthThenSymbolOrder()
    {
        var model = CrunchModel.FromCodeSizes([1, 2, 2])!;
        var reader = new CrunchBitReader([0x58], 0, 1);

        Assert.Equal(0, model.Decode(reader));
        Assert.Equal(1, model.Decode(reader));
        Assert.Equal(2, model.Decode(reader));
    }

    [Fact]
    public void BitReaderReadsMostSignificantBitsFirstAndPadsWithZeros()
    {
        var reader = new CrunchBitReader([0xA5], 0, 1);

        Assert.Equal(0b1010u, reader.Bits(4));
        Assert.Equal(0b0101u, reader.Bits(4));
        Assert.Equal(0u, reader.Bits(8));
    }

    [Fact]
    public void HeaderWithAValidLayoutIsAccepted()
    {
        var header = CrunchHeader.Parse(ValidHeader());

        Assert.True(header.IsOk);
        Assert.Equal(4, header.Value!.Width);
        Assert.Equal(4, header.Value!.Height);
        Assert.Equal(0, header.Value!.Format);
        Assert.Equal(96, header.Value!.LevelEnd(0));
    }

    [Fact]
    public void HeaderWithoutTheSignatureIsRefused()
    {
        var data = ValidHeader();
        data[0] = 0;

        Assert.Equal("crunch signature is missing", CrunchHeader.Parse(data).Error);
    }

    [Fact]
    public void CubemapCrunchFilesAreRefusedForNow()
    {
        var data = ValidHeader();
        data[17] = 6;

        Assert.Equal("cubemap crunch textures cannot be decoded yet", CrunchHeader.Parse(data).Error);
    }

    [Fact]
    public void ShortInputIsRefusedBeforeAnyRead()
    {
        Assert.Equal("crunch data is shorter than its header", CrunchDecoder.Decode(28, 4, 4, new byte[10]).Error);
    }
}
