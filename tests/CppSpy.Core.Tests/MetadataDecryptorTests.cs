using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class MetadataDecryptorTests
{
    [Theory]
    [InlineData(31, 0x5A)]
    [InlineData(29, 0xC3)]
    public void ParsesFileXoredWithOneByteKey(int version, int key)
    {
        var fixture = MetadataFixture.Build(version);
        var encrypted = XorWith(fixture.Data, new[] { (byte)key });

        var result = MetadataParser.Parse(encrypted);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(MetadataParser.Parse(fixture.Data).Value!.Types.Length, result.Value!.Types.Length);
        Assert.Contains(result.Value!.Warnings, warning => warning.Contains("1-byte key", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(3, 31)]
    [InlineData(4, 31)]
    [InlineData(5, 29)]
    [InlineData(8, 31)]
    public void ParsesFileXoredWithRepeatingKey(int keyLength, int version)
    {
        var fixture = MetadataFixture.Build(version);
        var key = Enumerable.Range(0, keyLength).Select(i => (byte)(0x3D + 77 * i)).ToArray();
        var encrypted = XorWith(fixture.Data, key);

        var decrypted = MetadataDecryptor.Decrypt(encrypted);

        Assert.True(decrypted.IsOk, decrypted.Error);
        Assert.Equal(key, decrypted.Value!.Key);
        Assert.Equal(fixture.Data, decrypted.Value.Data);
        Assert.True(MetadataParser.Parse(encrypted).IsOk);
    }

    [Fact]
    public void KeyRecoveredFromHeaderIsTheKeyUsed()
    {
        var fixture = MetadataFixture.Build(31);
        var key = new byte[] { 0x11, 0x22, 0x33 };
        var encrypted = XorWith(fixture.Data, key);

        var decrypted = MetadataDecryptor.Decrypt(encrypted);

        Assert.True(decrypted.IsOk, decrypted.Error);
        Assert.Equal(key, decrypted.Value!.Key);
        Assert.Equal(fixture.Data, decrypted.Value.Data);
    }

    [Fact]
    public void StandardFileIsNotDecryptedAndHasNoWarning()
    {
        var fixture = MetadataFixture.Build(31);

        var result = MetadataParser.Parse(fixture.Data);

        Assert.True(result.IsOk, result.Error);
        Assert.DoesNotContain(result.Value!.Warnings, warning => warning.Contains("xor", StringComparison.Ordinal));
    }

    [Fact]
    public void EncryptedFileWithTruncatedTablesFailsWithoutThrowing()
    {
        var fixture = MetadataFixture.Build(31);
        var encrypted = XorWith(fixture.Data, new byte[] { 0x42, 0x13 });
        var truncated = encrypted[..(encrypted.Length / 2)];

        var result = MetadataParser.Parse(truncated);

        Assert.False(result.IsOk);
        Assert.Contains("xor", result.Error!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    [InlineData(300)]
    [InlineData(8000)]
    public void RandomBytesFailWithoutThrowing(int length)
    {
        var data = new byte[length];
        new Random(length + 7).NextBytes(data);

        var result = MetadataDecryptor.Decrypt(data);

        Assert.False(result.IsOk);
        Assert.False(MetadataParser.Parse(data).IsOk);
    }

    [Fact]
    public void XorOfMagicWithOtherKeyIsRejectedWhenHeaderIsNotPlausible()
    {
        var fixture = MetadataFixture.Build(31);
        var data = (byte[])fixture.Data.Clone();
        var key = new byte[] { 0x7F };
        for (int i = 8; i < 256; i++) data[i] = (byte)(data[i] ^ 0x99);
        var encrypted = XorWith(data, key);

        var result = MetadataDecryptor.Decrypt(encrypted);

        Assert.False(result.IsOk);
    }

    [Fact]
    public void ReplacedLiteralIsWrittenEncryptedWithTheSameKey()
    {
        var fixture = MetadataFixture.Build(31);
        var key = new byte[] { 0x21, 0x9C, 0x4E };
        var encrypted = XorWith(fixture.Data, key);

        var patched = LiteralPatcher.Apply(encrypted, new Dictionary<int, string> { [2] = "replaced text" });

        Assert.True(patched.IsOk, patched.Error);
        Assert.NotEqual(MetadataParser.Sanity, BitConverter.ToUInt32(patched.Value!, 0));
        var decrypted = MetadataDecryptor.Decrypt(patched.Value!);
        Assert.True(decrypted.IsOk, decrypted.Error);
        Assert.Equal(key, decrypted.Value!.Key);
        var parsed = MetadataParser.Parse(decrypted.Value.Data);
        Assert.True(parsed.IsOk, parsed.Error);
        Assert.Equal("replaced text", parsed.Value!.OriginalStringLiteral(2));
        Assert.Equal("literal 3 of the metadata fixture", parsed.Value.OriginalStringLiteral(3));
    }

    private static byte[] XorWith(byte[] data, byte[] key)
    {
        var result = (byte[])data.Clone();
        for (int i = 0; i < result.Length; i++) result[i] ^= key[i % key.Length];
        return result;
    }
}
