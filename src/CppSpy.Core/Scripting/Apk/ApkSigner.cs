using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using static CppSpy.Core.Scripting.Apk.SigningBytes;

namespace CppSpy.Core.Scripting.Apk;

internal static class ApkSigner
{
    private const string ManifestName = "META-INF/MANIFEST.MF";
    private const string SignatureName = "META-INF/CERT.SF";
    private const string CertificateName = "META-INF/CERT.RSA";

    public static Result<IReadOnlyList<(string Name, byte[] Data, ushort Time, ushort Date)>> ManifestFiles(IReadOnlyList<(string Name, byte[] Digest)> entries, ApkSigningKey key, DateTime now)
    {
        if (entries.Count + 3 > ushort.MaxValue) return Result<IReadOnlyList<(string, byte[], ushort, ushort)>>.Fail("the package has too many files to sign");
        var sections = entries.Select(entry => (entry.Name, Section: JarManifest.Section(entry.Name, entry.Digest))).ToList();
        byte[] manifest = Encoding.UTF8.GetBytes(JarManifest.Header() + string.Concat(sections.Select(item => item.Section)));
        byte[] signature = Encoding.UTF8.GetBytes(JarManifest.SignatureFile(manifest, sections));
        byte[] certificate = Pkcs7Signature.Create(signature, key);
        var (time, date) = DosStamp(now);
        return Result<IReadOnlyList<(string, byte[], ushort, ushort)>>.Ok(
        [
            (ManifestName, manifest, time, date),
            (SignatureName, signature, time, date),
            (CertificateName, certificate, time, date),
        ]);
    }

    public static Result<ApkSigningPlan> Plan(string signablePath, ApkSigningKey key)
    {
        using var file = File.OpenRead(signablePath);
        var end = ZipEnd.Read(file);
        if (!end.IsOk) return Result<ApkSigningPlan>.Fail(end.Error!);
        var zip = end.Value!;
        var digest = new ChunkedDigest();
        digest.StartSection();
        digest.WriteRange(file, 0, zip.CdOffset);
        digest.StartSection();
        digest.WriteRange(file, zip.CdOffset, zip.EndOffset - zip.CdOffset);
        digest.StartSection();
        digest.WriteRange(file, zip.EndOffset, file.Length - zip.EndOffset);
        byte[] block = ApkSigningBlock.Build(digest.Finish(), key);
        if (zip.OffsetWidth == 4 && zip.CdOffset + block.Length > uint.MaxValue) return Result<ApkSigningPlan>.Fail("the package is too large for the zip format");
        return Result<ApkSigningPlan>.Ok(new ApkSigningPlan(zip.CdOffset, zip.OffsetField, zip.OffsetWidth, block));
    }

    internal static byte[] Sha256(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        return SHA256.HashData(stream);
    }

    public static (ushort Time, ushort Date) DosStamp(DateTime value) =>
        ((ushort)((value.Hour << 11) | (value.Minute << 5) | (value.Second / 2)), (ushort)(((value.Year - 1980) << 9) | (value.Month << 5) | value.Day));
}
