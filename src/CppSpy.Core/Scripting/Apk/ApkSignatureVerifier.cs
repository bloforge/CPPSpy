using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using static CppSpy.Core.Scripting.Apk.SigningBytes;

namespace CppSpy.Core.Scripting.Apk;

public static class ApkSignatureVerifier
{
    private const string ManifestName = "META-INF/MANIFEST.MF";
    private const string SignatureName = "META-INF/CERT.SF";
    private const string CertificateName = "META-INF/CERT.RSA";
    private const string Break = "\r\n\r\n";
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("APK Sig Block 42");

    private sealed record SigningBlock(long Start, Dictionary<uint, byte[]> Values);

    public static Result<ApkSignatureStatus> Verify(string path)
    {
        try
        {
            using var file = File.OpenRead(path);
            var end = ZipEnd.Read(file);
            if (!end.IsOk) return Result<ApkSignatureStatus>.Fail(end.Error!);
            string? problem = null;
            bool v2 = false, v3 = false;
            var block = ReadBlock(file, end.Value!);
            if (block.IsOk)
            {
                byte[] digest = ContentDigest(file, end.Value!, block.Value!.Start);
                string? v2Problem = Signers(block.Value.Values, ApkSigningBlock.V2Id, digest, v3: false);
                string? v3Problem = Signers(block.Value.Values, ApkSigningBlock.V3Id, digest, v3: true);
                v2 = v2Problem is null;
                v3 = v3Problem is null;
                problem = v2Problem ?? v3Problem;
            }
            else problem = block.Error;
            string? v1Problem = VerifyV1(path);
            return Result<ApkSignatureStatus>.Ok(new ApkSignatureStatus(v1Problem is null, v2, v3, v1Problem ?? problem));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException or CryptographicException)
        {
            return Result<ApkSignatureStatus>.Fail($"cannot read the signatures: {exception.Message}");
        }
    }

    private static Result<SigningBlock> ReadBlock(Stream file, ZipEnd end)
    {
        long cdOffset = end.CdOffset;
        if (cdOffset < 32) return Result<SigningBlock>.Fail("no apk signing block");
        var tail = ReadAt(file, cdOffset - 24, 24);
        if (!tail.AsSpan(8).SequenceEqual(Magic)) return Result<SigningBlock>.Fail("no apk signing block");
        ulong size = BinaryPrimitives.ReadUInt64LittleEndian(tail);
        if (size < 24 || size + 8 > (ulong)cdOffset) return Result<SigningBlock>.Fail("apk signing block is out of range");
        if (size - 24 > int.MaxValue) return Result<SigningBlock>.Fail("apk signing block is too large");
        long start = cdOffset - (long)size - 8;
        if (BinaryPrimitives.ReadUInt64LittleEndian(ReadAt(file, start, 8)) != size) return Result<SigningBlock>.Fail("apk signing block sizes differ");
        var reader = new SigningReader(ReadAt(file, start + 8, (int)(size - 24)));
        var values = new Dictionary<uint, byte[]>();
        while (!reader.AtEnd)
        {
            ulong length = reader.ReadU64();
            if (length < 4 || length - 4 > (ulong)int.MaxValue) return Result<SigningBlock>.Fail("apk signing block pair is damaged");
            uint id = reader.ReadU32();
            byte[] value = reader.ReadBytes((long)length - 4);
            values.TryAdd(id, value);
        }
        return Result<SigningBlock>.Ok(new SigningBlock(start, values));
    }

    private static byte[] ContentDigest(Stream file, ZipEnd end, long blockStart)
    {
        var digest = new ChunkedDigest();
        digest.StartSection();
        digest.WriteRange(file, 0, blockStart);
        digest.StartSection();
        WriteRangePatched(digest, file, end.CdOffset, end.EndOffset, end, blockStart);
        digest.StartSection();
        WriteRangePatched(digest, file, end.EndOffset, file.Length, end, blockStart);
        return digest.Finish();
    }

    private static void WriteRangePatched(ChunkedDigest digest, Stream file, long start, long stop, ZipEnd end, long blockStart)
    {
        long field = end.OffsetField;
        if (field < start || field + end.OffsetWidth > stop)
        {
            digest.WriteRange(file, start, stop - start);
            return;
        }
        digest.WriteRange(file, start, field - start);
        digest.Write(end.OffsetWidth == 8 ? U64((ulong)blockStart) : U32((uint)blockStart));
        digest.WriteRange(file, field + end.OffsetWidth, stop - field - end.OffsetWidth);
    }

    private static string? Signers(Dictionary<uint, byte[]> values, uint id, byte[] digest, bool v3)
    {
        string scheme = v3 ? "v3" : "v2";
        if (!values.TryGetValue(id, out var value)) return $"no {scheme} signature block";
        var signers = new SigningReader(value).ReadSub();
        int count = 0;
        while (!signers.AtEnd)
        {
            string? problem = CheckSigner(signers.ReadSub(), digest, v3);
            if (problem is not null) return $"{scheme} {problem}";
            count++;
        }
        return count == 0 ? $"no {scheme} signers" : null;
    }

    private static string? CheckSigner(SigningReader signer, byte[] digest, bool v3)
    {
        byte[] signedData = signer.ReadLp();
        uint sdkMin = 0, sdkMax = 0;
        if (v3)
        {
            sdkMin = signer.ReadU32();
            sdkMax = signer.ReadU32();
        }
        var signatures = signer.ReadSub();
        byte[] publicKey = signer.ReadLp();

        var data = new SigningReader(signedData);
        var digests = data.ReadSub();
        bool digestMatches = false;
        while (!digests.AtEnd)
        {
            var element = digests.ReadSub();
            uint algorithm = element.ReadU32();
            byte[] expected = element.ReadLp();
            if (algorithm == ApkSigningBlock.RsaPkcs1Sha256 && expected.AsSpan().SequenceEqual(digest)) digestMatches = true;
        }
        if (!digestMatches) return "digest does not match the file";
        byte[] certificate = data.ReadSub().ReadLp();
        if (v3)
        {
            if (data.ReadU32() != sdkMin || data.ReadU32() != sdkMax) return "sdk range differs between the signer and the signed data";
        }
        using var cert = new X509Certificate2(certificate);
        using var certKey = cert.GetRSAPublicKey();
        if (certKey is null || !certKey.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(publicKey)) return "public key does not match the certificate";

        using var verifier = RSA.Create();
        verifier.ImportSubjectPublicKeyInfo(publicKey, out _);
        bool signed = false;
        while (!signatures.AtEnd)
        {
            var element = signatures.ReadSub();
            uint algorithm = element.ReadU32();
            byte[] signature = element.ReadLp();
            if (algorithm == ApkSigningBlock.RsaPkcs1Sha256 && verifier.VerifyData(signedData, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)) signed = true;
        }
        return signed ? null : "signature does not verify";
    }

    private static string? VerifyV1(string path)
    {
        try
        {
            return VerifyV1Entries(path);
        }
        catch (Exception exception) when (exception is InvalidDataException or CryptographicException)
        {
            return $"the v1 signature files are damaged: {exception.Message}";
        }
    }

    private static string? VerifyV1Entries(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var manifestEntry = zip.GetEntry(ManifestName);
        var signatureEntry = zip.GetEntry(SignatureName);
        var certificateEntry = zip.GetEntry(CertificateName);
        if (manifestEntry is null || signatureEntry is null || certificateEntry is null) return "no v1 signature files";
        byte[] manifest = ReadEntry(manifestEntry), signature = ReadEntry(signatureEntry), certificate = ReadEntry(certificateEntry);
        if (Pkcs7Signature.Check(certificate, signature) is not null) return "CERT.RSA does not verify CERT.SF";

        string manifestText = Encoding.UTF8.GetString(manifest);
        string signatureText = Encoding.UTF8.GetString(signature);
        int mainEnd = signatureText.IndexOf(Break, StringComparison.Ordinal);
        if (mainEnd < 0 || JarManifest.Attribute(signatureText[..(mainEnd + 4)], "SHA-256-Digest-Manifest") != Convert.ToBase64String(SHA256.HashData(manifest)))
            return "CERT.SF does not match MANIFEST.MF";
        var manifestSections = JarManifest.Sections(manifestText);
        var signatureSections = JarManifest.Sections(signatureText);
        foreach (var entry in zip.Entries)
        {
            if (entry.FullName.EndsWith('/') || entry.FullName.StartsWith("META-INF/", StringComparison.Ordinal)) continue;
            if (!manifestSections.TryGetValue(entry.FullName, out var section)) return $"{entry.FullName} is not in MANIFEST.MF";
            if (JarManifest.Attribute(section, "SHA-256-Digest") != Convert.ToBase64String(ApkSigner.Sha256(entry))) return $"{entry.FullName} does not match MANIFEST.MF";
            if (!signatureSections.TryGetValue(entry.FullName, out var listed)) return $"{entry.FullName} is not in CERT.SF";
            if (JarManifest.Attribute(listed, "SHA-256-Digest") != Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(section)))) return $"{entry.FullName} does not match CERT.SF";
        }
        return null;
    }

    private static byte[] ReadEntry(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }

    private static byte[] ReadAt(Stream file, long offset, int count)
    {
        var bytes = new byte[count];
        file.Position = offset;
        file.ReadExactly(bytes);
        return bytes;
    }
}
