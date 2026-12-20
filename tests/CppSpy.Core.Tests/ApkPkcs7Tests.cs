using CppSpy.Core.Scripting.Apk;

namespace CppSpy.Core.Tests;

public class ApkPkcs7Tests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-pkcs7-" + Guid.NewGuid().ToString("N"));
    private readonly ApkSigningKey _key;

    public ApkPkcs7Tests()
    {
        _key = ApkSigningKey.LoadOrCreate(_folder).Unwrap();
    }

    public void Dispose()
    {
        _key.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Signature_checks_only_against_the_content_it_signed()
    {
        byte[] content = ApkTestPackage.Bytes(500, 3);
        byte[] signature = Pkcs7Signature.Create(content, _key);
        Assert.Null(Pkcs7Signature.Check(signature, content));
        Assert.NotNull(Pkcs7Signature.Check(signature, ApkTestPackage.Bytes(500, 4)));
    }
}
