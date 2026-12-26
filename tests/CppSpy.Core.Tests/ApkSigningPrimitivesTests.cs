using System.Security.Cryptography;
using CppSpy.Core.Scripting.Apk;

namespace CppSpy.Core.Tests;

public class ApkSigningPrimitivesTests
{
    private static byte[] Sha256(params byte[][] parts)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var part in parts) hash.AppendData(part);
        return hash.GetHashAndReset();
    }

    private static byte[] ChunkDigest(byte[] chunk) =>
        Sha256([0xA5], [(byte)chunk.Length, (byte)(chunk.Length >> 8), (byte)(chunk.Length >> 16), (byte)(chunk.Length >> 24)], chunk);

    private static byte[] TopDigest(params byte[][] digests)
    {
        var parts = new List<byte[]> { new byte[] { 0x5A, (byte)digests.Length, 0, 0, 0 } };
        parts.AddRange(digests);
        return Sha256(parts.ToArray());
    }

    [Fact]
    public void Chunked_digest_splits_each_megabyte_and_hashes_the_chunk_list()
    {
        byte[] data = ApkTestPackage.Bytes(2_500_000, 7);
        var digest = new ChunkedDigest();
        digest.StartSection();
        digest.Write(data);
        byte[] expected = TopDigest(
            ChunkDigest(data[..(1 << 20)]),
            ChunkDigest(data[(1 << 20)..(2 << 20)]),
            ChunkDigest(data[(2 << 20)..]));
        Assert.Equal(expected, digest.Finish());
    }

    [Fact]
    public void Chunked_digest_starts_a_new_chunk_at_each_section()
    {
        byte[] first = [1, 2, 3], second = [4, 5];
        var digest = new ChunkedDigest();
        digest.StartSection();
        digest.Write(first);
        digest.StartSection();
        digest.Write(second);
        Assert.Equal(TopDigest(ChunkDigest(first), ChunkDigest(second)), digest.Finish());
    }

    [Fact]
    public void Der_encodes_the_sha256_content_type_oid_as_known_bytes()
    {
        Assert.Equal(new byte[] { 0x06, 0x09, 0x2A, 0x86, 0x48, 0x86, 0xF7, 0x0D, 0x01, 0x07, 0x02 }, Der.Oid("1.2.840.113549.1.7.2"));
    }

    [Fact]
    public void Der_uses_long_form_lengths_above_127_bytes()
    {
        var encoded = Der.Tlv(0x04, new byte[200]);
        Assert.Equal(new byte[] { 0x04, 0x81, 0xC8 }, encoded[..3]);
        Assert.Equal(203, encoded.Length);
    }

    [Fact]
    public void Der_integer_adds_a_zero_byte_when_the_high_bit_is_set()
    {
        Assert.Equal(new byte[] { 0x02, 0x02, 0x00, 0x80 }, Der.Integer(new byte[] { 0x80 }));
        Assert.Equal(new byte[] { 0x02, 0x01, 0x05 }, Der.Integer(new byte[] { 0x00, 0x05 }));
    }

    [Fact]
    public void Der_reader_reads_back_nested_elements()
    {
        byte[] encoded = Der.Sequence(Der.Integer(1), Der.OctetString([9, 8]));
        var outer = new DerReader(encoded).Read().Children();
        Assert.Equal(new byte[] { 0x02, 0x01, 0x01 }, outer.Read().Raw);
        Assert.Equal(new byte[] { 9, 8 }, outer.Read().Content);
        Assert.True(outer.AtEnd);
    }

    [Fact]
    public void Der_reader_refuses_a_length_with_the_top_bit_set()
    {
        byte[] encoded = [0x30, 0x84, 0x80, 0x00, 0x00, 0x00, 0x01];
        Assert.Throws<InvalidDataException>(() => new DerReader(encoded).Read());
    }

    [Fact]
    public void Jar_manifest_folds_lines_at_72_bytes_and_reads_them_back()
    {
        string name = new string('a', 100);
        string section = JarManifest.Section(name, new byte[32]);
        foreach (string line in section.Split("\r\n", StringSplitOptions.RemoveEmptyEntries))
            Assert.True(line.Length <= 72, line);
        Assert.Equal(name, JarManifest.Attribute(section, "Name"));
    }

    [Fact]
    public void Jar_manifest_finds_each_section_by_its_name()
    {
        string manifest = JarManifest.Header() + JarManifest.Section("a.txt", new byte[32]) + JarManifest.Section("b/c.bin", new byte[32]);
        var sections = JarManifest.Sections(manifest);
        Assert.Equal(2, sections.Count);
        Assert.Equal("b/c.bin", JarManifest.Attribute(sections["b/c.bin"], "Name"));
        Assert.Equal(JarManifest.Section("b/c.bin", new byte[32]), sections["b/c.bin"]);
    }

    [Fact]
    public void Crc32_matches_the_standard_check_value()
    {
        Assert.Equal(0xCBF43926u, SigningBytes.Crc32("123456789"u8));
    }
}
