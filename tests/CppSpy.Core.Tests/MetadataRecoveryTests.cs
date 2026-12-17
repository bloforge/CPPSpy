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
