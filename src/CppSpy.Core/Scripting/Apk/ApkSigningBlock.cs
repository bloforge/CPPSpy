using System.Security.Cryptography;
using System.Text;
using static CppSpy.Core.Scripting.Apk.SigningBytes;

namespace CppSpy.Core.Scripting.Apk;

internal static class ApkSigningBlock
{
    public const uint V2Id = 0x7109871A;
    public const uint V3Id = 0xF05368C0;
    public const uint RsaPkcs1Sha256 = 0x0103;
    public const uint MinSdk = 28;
    public const uint MaxSdk = int.MaxValue;
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("APK Sig Block 42");

    public static byte[] Build(byte[] contentDigest, ApkSigningKey key)
    {
        var v2 = Pair(V2Id, Lp(Lp(Signer(contentDigest, key, v3: false))));
        var v3 = Pair(V3Id, Lp(Lp(Signer(contentDigest, key, v3: true))));
        var body = Join(v2, v3);
        ulong size = (ulong)body.Length + 24;
        return Join(U64(size), body, U64(size), Magic);
    }

    private static byte[] Pair(uint id, byte[] value) => Join(U64((ulong)value.Length + 4), U32(id), value);

    private static byte[] Signer(byte[] digest, ApkSigningKey key, bool v3)
    {
        byte[] sdk = v3 ? Join(U32(MinSdk), U32(MaxSdk)) : [];
        byte[] signedData = Join(
            Lp(Lp(Join(U32(RsaPkcs1Sha256), Lp(digest)))),
            Lp(Lp(key.Certificate.RawData)),
            sdk,
            Lp([]));
        byte[] signature = key.Rsa.SignData(signedData, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        byte[] signatures = Lp(Lp(Join(U32(RsaPkcs1Sha256), Lp(signature))));
        return Join(Lp(signedData), sdk, signatures, Lp(key.PublicKey));
    }
}
