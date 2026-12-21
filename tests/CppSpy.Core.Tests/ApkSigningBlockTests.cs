using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using CppSpy.Core.Scripting.Apk;

namespace CppSpy.Core.Tests;

public class ApkSigningBlockTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-signing-block-" + Guid.NewGuid().ToString("N"));
    private readonly ApkSigningKey _key;
    private readonly byte[] _digest = Enumerable.Repeat((byte)7, 32).ToArray();

    public ApkSigningBlockTests()
    {
        Directory.CreateDirectory(_folder);
        _key = ApkSigningKey.LoadOrCreate(_folder).Unwrap();
    }

    public void Dispose()
    {
        _key.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private static Dictionary<uint, byte[]> Pairs(byte[] block)
    {
        var pairs = new Dictionary<uint, byte[]>();
        var reader = new SigningReader(block[8..^24]);
        while (!reader.AtEnd)
        {
            ulong length = reader.ReadU64();
            uint id = reader.ReadU32();
            pairs[id] = reader.ReadBytes((long)length - 4);
        }
        return pairs;
    }

    [Fact]
    public void BlockStartsAndEndsWithTheSizeAndTheMagic()
    {
        byte[] block = ApkSigningBlock.Build(_digest, _key);
        ulong size = BinaryPrimitives.ReadUInt64LittleEndian(block);
        Assert.Equal((ulong)block.Length - 8, size);
        Assert.Equal(size, BinaryPrimitives.ReadUInt64LittleEndian(block.AsSpan(block.Length - 24)));
        Assert.Equal("APK Sig Block 42", Encoding.ASCII.GetString(block, block.Length - 16, 16));
    }

    [Fact]
    public void BlockHoldsTheV2AndV3PairsWithTheSpecIds()
    {
        var pairs = Pairs(ApkSigningBlock.Build(_digest, _key));
        Assert.Equal(new uint[] { 0x7109871A, 0xF05368C0 }, pairs.Keys.OrderBy(id => id == 0x7109871A ? 0 : 1));
        Assert.Equal(0x7109871Au, ApkSigningBlock.V2Id);
        Assert.Equal(0xF05368C0u, ApkSigningBlock.V3Id);
    }

    [Fact]
    public void V2SignerHoldsSignedDataSignaturesAndPublicKeyInThatOrder()
    {
        var signers = new SigningReader(Pairs(ApkSigningBlock.Build(_digest, _key))[ApkSigningBlock.V2Id]).ReadSub();
        var signer = signers.ReadSub();
        Assert.True(signers.AtEnd);
        byte[] signedData = signer.ReadLp();
        var signatures = signer.ReadSub();
        byte[] publicKey = signer.ReadLp();
        Assert.True(signer.AtEnd);
        Assert.Equal(_key.PublicKey, publicKey);
        var element = signatures.ReadSub();
        Assert.Equal(0x0103u, element.ReadU32());
        Assert.NotEmpty(signedData);
    }

    [Fact]
    public void V2SignedDataHoldsDigestsCertificatesAndAttributesOnly()
    {
        var signers = new SigningReader(Pairs(ApkSigningBlock.Build(_digest, _key))[ApkSigningBlock.V2Id]).ReadSub();
        var signer = signers.ReadSub();
        var data = new SigningReader(signer.ReadLp());
        var digests = data.ReadSub().ReadSub();
        Assert.Equal(0x0103u, digests.ReadU32());
        Assert.Equal(_digest, digests.ReadLp());
        var certificates = data.ReadSub();
        Assert.Equal(_key.Certificate.RawData, certificates.ReadLp());
        Assert.True(certificates.AtEnd);
        Assert.Empty(data.ReadLp());
        Assert.True(data.AtEnd);
    }

    [Fact]
    public void V3SignedDataCarriesTheSdkRangeBetweenCertificatesAndAttributes()
    {
        var signers = new SigningReader(Pairs(ApkSigningBlock.Build(_digest, _key))[ApkSigningBlock.V3Id]).ReadSub();
        var signer = signers.ReadSub();
        var data = new SigningReader(signer.ReadLp());
        data.ReadSub();
        data.ReadSub();
        Assert.Equal(28u, data.ReadU32());
        Assert.Equal(int.MaxValue, (int)data.ReadU32());
        Assert.Empty(data.ReadLp());
        Assert.True(data.AtEnd);
        Assert.Equal(28u, signer.ReadU32());
        Assert.Equal(int.MaxValue, (int)signer.ReadU32());
    }

    [Fact]
    public void SignatureOverTheSignedDataVerifiesWithTheKey()
    {
        var signers = new SigningReader(Pairs(ApkSigningBlock.Build(_digest, _key))[ApkSigningBlock.V2Id]).ReadSub();
        var signer = signers.ReadSub();
        byte[] signedData = signer.ReadLp();
        var element = signer.ReadSub().ReadSub();
        Assert.Equal(0x0103u, element.ReadU32());
        byte[] signature = element.ReadLp();
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(_key.PublicKey, out _);
        Assert.True(rsa.VerifyData(signedData, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
    }
}
