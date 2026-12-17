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

    [Fact]
    public void StandardMetadataIsNotRepaired()
    {
        var standard = MetadataFixture.Build(31).Data;

        Assert.False(MetadataRecovery.NeedsRepair(standard));
        Assert.False(MetadataRecovery.Recover(standard).IsOk);
    }

    [Fact]
    public void ScrambledHeaderNeedsRepairAndRepairedFileDoesNot()
    {
        var fixture = MetadataFixture.Build(31);
        var broken = Scrambled(fixture.Data, 2);

        Assert.True(MetadataRecovery.NeedsRepair(broken));
        var recovered = MetadataRecovery.Recover(broken);

        Assert.True(recovered.IsOk, recovered.Error);
        Assert.True(MetadataParser.Parse(recovered.Value!.Data).IsOk);
        Assert.False(MetadataRecovery.NeedsRepair(recovered.Value!.Data));
        Assert.False(MetadataRecovery.Recover(recovered.Value!.Data).IsOk);
    }

    [Theory]
    [InlineData(4096)]
    [InlineData(20000)]
    public void RandomBytesFailWithoutThrowing(int length)
    {
        var data = new byte[length];
        new Random(length).NextBytes(data);

        Assert.False(MetadataRecovery.Recover(data).IsOk);
    }

    [Fact(Timeout = 60000)]
    public async Task ZeroedFileFailsWithoutHanging()
    {
        var result = await Task.Run(() => MetadataRecovery.Recover(new byte[4 * 1024 * 1024]));

        Assert.False(result.IsOk);
    }

    [Fact(Timeout = 60000)]
    public async Task TruncatedFilesEitherParseOrFail()
    {
        var fixture = MetadataFixture.Build(31);
        foreach (int length in new[] { 5000, 9000, fixture.Data.Length - 100 })
        {
            var result = await Task.Run(() => MetadataRecovery.Recover(Scrambled(fixture.Data[..length], 9)));

            if (result.IsOk) Assert.True(MetadataParser.Parse(result.Value!.Data).IsOk);
            else Assert.False(string.IsNullOrEmpty(result.Error));
        }
    }

    [Fact]
    public void MissingTypeTableNamesTheRepairableVersions()
    {
        var fixture = MetadataFixture.Build(31);
        var broken = Scrambled(fixture.Data, 3);
        Array.Clear(broken, fixture.Offsets[19], fixture.Sizes[19]);

        var result = MetadataRecovery.Recover(broken);

        Assert.False(result.IsOk);
        Assert.Contains("29 and 31", result.Error!);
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
