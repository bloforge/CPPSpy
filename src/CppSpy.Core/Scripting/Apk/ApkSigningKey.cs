using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CppSpy.Core.Scripting.Apk;

public sealed class ApkSigningKey : IDisposable
{
    public const string FileName = "apk-signing.pfx";
    private const string Subject = "CN=CPPSpy";

    private ApkSigningKey(X509Certificate2 certificate, RSA rsa)
    {
        Certificate = certificate;
        Rsa = rsa;
    }

    public X509Certificate2 Certificate { get; }

    public RSA Rsa { get; }

    public byte[] PublicKey => Rsa.ExportSubjectPublicKeyInfo();

    public static string DefaultFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CPPSpy");

    public static Result<ApkSigningKey> LoadOrCreate(string folder)
    {
        string path = Path.Combine(folder, FileName);
        try
        {
            Directory.CreateDirectory(folder);
            if (!File.Exists(path)) Create(path);
            var certificate = new X509Certificate2(path, string.Empty, X509KeyStorageFlags.EphemeralKeySet);
            var rsa = certificate.GetRSAPrivateKey();
            if (rsa is null)
            {
                certificate.Dispose();
                return Result<ApkSigningKey>.Fail($"{PathDisplay.Mask(path)} has no rsa private key");
            }
            return Result<ApkSigningKey>.Ok(new ApkSigningKey(certificate, rsa));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return Result<ApkSigningKey>.Fail($"cannot use the signing key {PathDisplay.Mask(path)}: {exception.Message}");
        }
    }

    public void Dispose()
    {
        Rsa.Dispose();
        Certificate.Dispose();
    }

    private static void Create(string path)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(Subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(30));
        byte[] pfx = certificate.Export(X509ContentType.Pfx, string.Empty);
        AtomicFile.Write(path, stream => stream.Write(pfx));
    }
}
