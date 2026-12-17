using System.Buffers.Binary;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class MetadataRecoveryTests
{
    [Theory]
    [InlineData(31)]
    [InlineData(29)]
    public void RestoresTableOffsetsFromScrambledHeader(int version)
    {
        var fixture = MetadataFixture.Build(version);
        var recovered = MetadataRecovery.Recover(Scrambled(fixture.Data, 7));

        Assert.True(recovered.IsOk, recovered.Error);
        for (int table = 0; table <= 21; table++)
        {
            var (offset, size) = Header(recovered.Value!.Data, table);
            Assert.Equal(fixture.Offsets[table], offset);
            Assert.Equal(fixture.Sizes[table], size);
        }
    }

    [Theory]
    [InlineData(31)]
    [InlineData(29)]
    public void RestoresEveryTableAndTheWholeFile(int version)
    {
        var fixture = MetadataFixture.Build(version);
        var recovered = MetadataRecovery.Recover(Scrambled(fixture.Data, 11));

        Assert.True(recovered.IsOk, recovered.Error);
        for (int table = 0; table < fixture.Offsets.Length; table++)
        {
            var (offset, size) = Header(recovered.Value!.Data, table);
            Assert.True(fixture.Offsets[table] == offset && fixture.Sizes[table] == size, $"table {table} differs");
        }
        Assert.Equal(fixture.Data, recovered.Value!.Data);
    }

    [Theory]
    [InlineData(0, 0x5A)]
    [InlineData(1, 0x10)]
    [InlineData(7, 0xC3)]
    public void RestoresEncryptedStringsWithEachCipher(int mul, int add)
    {
        var plain = MetadataFixture.Build(31);
        var encrypted = MetadataFixture.Build(31, (mul, add));
        var recovered = MetadataRecovery.Recover(Scrambled(encrypted.Data, 5));

        Assert.True(recovered.IsOk, recovered.Error);
        Assert.Equal(plain.Data, recovered.Value!.Data);
        Assert.Contains(recovered.Value!.Report.Notes, note => note.Contains("decrypted"));
    }

    [Fact]
    public void KeepsPaddingOfTheStringLiteralAndDefaultDataTables()
    {
        var fixture = MetadataFixture.Build();

        Assert.Equal(4, fixture.DefaultPad);
        var recovered = MetadataRecovery.Recover(Scrambled(fixture.Data, 3));

        Assert.True(recovered.IsOk, recovered.Error);
        Assert.Equal(fixture.Sizes[1], Header(recovered.Value!.Data, 1).Size);
        Assert.Equal(fixture.Offsets[8], Header(recovered.Value!.Data, 8).Offset);
    }

    internal static byte[] Scrambled(byte[] data, int seed)
    {
        var broken = (byte[])data.Clone();
        new Random(seed).NextBytes(broken.AsSpan(0, 256));
        return broken;
    }

    private static (int Offset, int Size) Header(byte[] data, int table) =>
        (BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(8 + 8 * table)), BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(12 + 8 * table)));
}
