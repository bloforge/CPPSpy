using CppSpy.Core.Scripting.Apk;

namespace CppSpy.Core.Tests;

public class ApkSigningKeyTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-apkkey-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    [Fact]
    public void Loading_twice_reuses_the_same_certificate()
    {
        using var first = ApkSigningKey.LoadOrCreate(_folder).Unwrap();
        using var second = ApkSigningKey.LoadOrCreate(_folder).Unwrap();
        Assert.Equal(first.Certificate.Thumbprint, second.Certificate.Thumbprint);
        Assert.True(File.Exists(Path.Combine(_folder, ApkSigningKey.FileName)));
    }

    [Fact]
    public void Loading_a_damaged_key_file_fails_with_a_message()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllBytes(Path.Combine(_folder, ApkSigningKey.FileName), [1, 2, 3]);
        var result = ApkSigningKey.LoadOrCreate(_folder);
        Assert.False(result.IsOk);
        Assert.StartsWith("cannot use the signing key", result.Error);
    }
}
