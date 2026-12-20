using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CppSpy.Core.Scripting.Apk;

internal static class Pkcs7Signature
{
    private const string SignedDataOid = "1.2.840.113549.1.7.2";
    private const string DataOid = "1.2.840.113549.1.7.1";
    private const string Sha256Oid = "2.16.840.1.101.3.4.2.1";
    private const string RsaOid = "1.2.840.113549.1.1.1";
    private const string ContentTypeOid = "1.2.840.113549.1.9.3";
    private const string MessageDigestOid = "1.2.840.113549.1.9.4";
    private const byte SetTag = 0x31;
    private const byte ImplicitZero = 0xA0;

    public static byte[] Create(byte[] content, ApkSigningKey key)
    {
        byte[] attributes = SigningBytes.Join(
            Der.Sequence(Der.Oid(ContentTypeOid), Der.Set(Der.Oid(DataOid))),
            Der.Sequence(Der.Oid(MessageDigestOid), Der.Set(Der.OctetString(SHA256.HashData(content)))));
        byte[] signedSet = Der.Tlv(SetTag, attributes);
        byte[] signature = key.Rsa.SignData(signedSet, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        byte[] digestAlgorithm = Der.Sequence(Der.Oid(Sha256Oid), Der.Null());
        byte[] issuerAndSerial = Der.Sequence(key.Certificate.IssuerName.RawData, Der.Integer(Reversed(key.Certificate.GetSerialNumber())));
        byte[] signerInfo = Der.Sequence(
            Der.Integer(1),
            issuerAndSerial,
            digestAlgorithm,
            Der.Tlv(ImplicitZero, attributes),
            Der.Sequence(Der.Oid(RsaOid), Der.Null()),
            Der.OctetString(signature));
        byte[] signedData = Der.Sequence(
            Der.Integer(1),
            Der.Set(digestAlgorithm),
            Der.Sequence(Der.Oid(DataOid)),
            Der.Tlv(ImplicitZero, key.Certificate.RawData),
            Der.Set(signerInfo));
        return Der.Sequence(Der.Oid(SignedDataOid), Der.Tlv(ImplicitZero, signedData));
    }

    public static string? Check(byte[] cms, byte[] content)
    {
        var contentInfo = new DerReader(cms).Read().Children();
        if (!contentInfo.Read().Raw.AsSpan().SequenceEqual(Der.Oid(SignedDataOid))) return "not a signed data block";
        var signedData = contentInfo.Read().Children().Read().Children();
        signedData.Read();
        signedData.Read();
        signedData.Read();
        byte[]? certificate = null;
        DerNode? signers = null;
        while (!signedData.AtEnd)
        {
            var node = signedData.Read();
            if (node.Tag == ImplicitZero) certificate ??= node.Children().Read().Raw;
            else if (node.Tag == SetTag) signers = node;
        }
        if (certificate is null || signers is null) return "no certificate or signer";

        var signer = signers.Children().Read().Children();
        signer.Read();
        signer.Read();
        signer.Read();
        var attributesNode = signer.Read();
        if (attributesNode.Tag != ImplicitZero) return "signed attributes are missing";
        signer.Read();
        byte[] signature = signer.Read().Content;

        bool digestMatches = false;
        var attributes = attributesNode.Children();
        while (!attributes.AtEnd)
        {
            var attribute = attributes.Read().Children();
            var type = attribute.Read();
            var value = attribute.Read().Children().Read();
            if (type.Raw.AsSpan().SequenceEqual(Der.Oid(MessageDigestOid)) && value.Content.AsSpan().SequenceEqual(SHA256.HashData(content))) digestMatches = true;
        }
        if (!digestMatches) return "message digest does not match";

        using var cert = new X509Certificate2(certificate);
        using var rsa = cert.GetRSAPublicKey();
        if (rsa is null) return "certificate has no rsa key";
        byte[] signedSet = Der.Tlv(SetTag, attributesNode.Content);
        return rsa.VerifyData(signedSet, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1) ? null : "signature does not verify";
    }

    private static byte[] Reversed(byte[] bytes) => bytes.Reverse().ToArray();
}
