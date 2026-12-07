using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class SerializedFileWriterTests
{
    private static void Put(List<byte> bytes, long value, int width, bool big)
    {
        for (int i = 0; i < width; i++)
        {
            int shift = big ? (width - 1 - i) * 8 : i * 8;
            bytes.Add((byte)(value >> shift));
        }
    }

    private static byte[] Build(uint version, bool big, byte[] payload)
    {
        int headerSize = version >= 22 ? 48 : 20;
        var meta = new List<byte>();
        meta.AddRange("2020.3.0f1\0"u8.ToArray());
        Put(meta, 0, 4, big);
        meta.Add(0);
        Put(meta, 1, 4, big);
        Put(meta, 49, 4, big);
        meta.Add(0);
        Put(meta, 0xFFFF, 2, big);
        meta.AddRange(new byte[16]);
        Put(meta, 1, 4, big);
        while ((headerSize + meta.Count) % 4 != 0) meta.Add(0);
        Put(meta, 1, 8, big);
        Put(meta, 0, version >= 22 ? 8 : 4, big);
        Put(meta, payload.Length, 4, big);
        Put(meta, 0, 4, big);
        Put(meta, 0, 4, big);
        Put(meta, 0, 4, big);
        if (version >= 20) Put(meta, 0, 4, big);
        meta.Add(0);

        long dataOffset = (headerSize + meta.Count + 3) & ~3L;
        long fileSize = dataOffset + payload.Length;
        var file = new List<byte>();
        Put(file, meta.Count, 4, true);
        Put(file, fileSize, 4, true);
        Put(file, version, 4, true);
        Put(file, dataOffset, 4, true);
        file.Add((byte)(big ? 1 : 0));
        file.AddRange(new byte[3]);
        if (version >= 22)
        {
            Put(file, meta.Count, 4, true);
            Put(file, fileSize, 8, true);
            Put(file, dataOffset, 8, true);
            file.AddRange(new byte[8]);
        }
        file.AddRange(meta);
        while (file.Count < dataOffset) file.Add(0);
        file.AddRange(payload);
        return file.ToArray();
    }

    [Theory]
    [InlineData(17u, true)]
    [InlineData(17u, false)]
    [InlineData(22u, true)]
    [InlineData(22u, false)]
    public void BuiltFileParsesWithTheObjectTableWhereExpected(uint version, bool big)
    {
        byte[] file = Build(version, big, "ABCDEFGH"u8.ToArray());

        var serialized = SerializedFile.Open(file).Value!;

        Assert.Equal(big, serialized.BigEndian);
        Assert.Equal(version >= 22 ? 96L : 68L, serialized.ObjectTableOffset);
        Assert.Equal("ABCDEFGH"u8.ToArray(), serialized.ObjectBytes(serialized.Objects[0]).Value);
    }

    [Theory]
    [InlineData(17u, true)]
    [InlineData(17u, false)]
    [InlineData(22u, true)]
    [InlineData(22u, false)]
    public void ReplacingWithTheSameBytesGivesTheInputBack(uint version, bool big)
    {
        byte[] file = Build(version, big, "ABCDEFGH"u8.ToArray());

        var result = SerializedFileWriter.Replace(file, new Dictionary<long, byte[]> { [1] = "ABCDEFGH"u8.ToArray() });

        Assert.True(result.IsOk);
        Assert.Equal(file, result.Value);
    }

    [Theory]
    [InlineData(17u, true)]
    [InlineData(17u, false)]
    [InlineData(22u, true)]
    [InlineData(22u, false)]
    public void SmallerObjectIsWrittenInPlaceWithItsSizeChanged(uint version, bool big)
    {
        byte[] file = Build(version, big, "ABCDEFGH"u8.ToArray());
        byte[] expected = (byte[])file.Clone();
        int dataOffset = version >= 22 ? 136 : 100;
        int sizeField = version >= 22 ? 112 : 80;
        "WXYZ"u8.ToArray().CopyTo(expected, dataOffset);
        var sizeBytes = new List<byte>();
        Put(sizeBytes, 4, 4, big);
        sizeBytes.CopyTo(expected, sizeField);

        var result = SerializedFileWriter.Replace(file, new Dictionary<long, byte[]> { [1] = "WXYZ"u8.ToArray() });

        Assert.True(result.IsOk);
        Assert.Equal(expected, result.Value);
        Assert.Equal("WXYZ"u8.ToArray(), SerializedFile.Open(result.Value!).Value!.ObjectBytes(SerializedFile.Open(result.Value!).Value!.Objects[0]).Value);
    }

    [Theory]
    [InlineData(17u, true)]
    [InlineData(17u, false)]
    [InlineData(22u, true)]
    [InlineData(22u, false)]
    public void LargerObjectIsAppendedAtTheNextEightByteBoundary(uint version, bool big)
    {
        byte[] file = Build(version, big, "ABCDEFGH"u8.ToArray());
        byte[] bigger = "0123456789ab"u8.ToArray();
        int dataOffset = version >= 22 ? 136 : 100;
        int offsetField = version >= 22 ? 104 : 76;
        int sizeField = version >= 22 ? 112 : 80;
        long appendAt = (file.Length + 7) & ~7L;
        var expected = new List<byte>(file);
        while (expected.Count < appendAt) expected.Add(0);
        expected.AddRange(bigger);
        var patch = expected.ToArray();
        var offsetBytes = new List<byte>();
        Put(offsetBytes, appendAt - dataOffset, version >= 22 ? 8 : 4, big);
        offsetBytes.CopyTo(patch, offsetField);
        var sizeBytes = new List<byte>();
        Put(sizeBytes, bigger.Length, 4, big);
        sizeBytes.CopyTo(patch, sizeField);
        long fileSize = patch.Length;
        var fileSizeBytes = new List<byte>();
        Put(fileSizeBytes, fileSize, 4, true);
        if (version < 22) fileSizeBytes.CopyTo(patch, 4);
        else
        {
            var wide = new List<byte>();
            Put(wide, fileSize, 8, true);
            wide.CopyTo(patch, 24);
        }

        var result = SerializedFileWriter.Replace(file, new Dictionary<long, byte[]> { [1] = bigger });

        Assert.True(result.IsOk);
        Assert.Equal(patch, result.Value);
        var reopened = SerializedFile.Open(result.Value!).Value!;
        Assert.Equal(bigger, reopened.ObjectBytes(reopened.Objects[0]).Value);
    }

    [Fact]
    public void UnknownObjectIsRefused()
    {
        byte[] file = Build(17, true, "ABCDEFGH"u8.ToArray());

        var result = SerializedFileWriter.Replace(file, new Dictionary<long, byte[]> { [99] = "x"u8.ToArray() });

        Assert.False(result.IsOk);
        Assert.Contains("99", result.Error);
    }

    [Fact]
    public void FileThatDoesNotParseIsRefused()
    {
        var result = SerializedFileWriter.Replace(new byte[] { 1, 2, 3 }, new Dictionary<long, byte[]> { [1] = "x"u8.ToArray() });

        Assert.False(result.IsOk);
    }
}
