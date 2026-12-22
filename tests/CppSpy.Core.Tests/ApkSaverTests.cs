using CppSpy.Core.Scripting.Apk;

namespace CppSpy.Core.Tests;

public class ApkSaverTests : IDisposable
{
    private const string Library = "lib/arm64-v8a/libil2cpp.so";
    private const string Metadata = "assets/bin/Data/Managed/Metadata/global-metadata.dat";
    private const string Asset = "assets/bin/Data/level0";
    private const string Dex = "classes.dex";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-apksaver-" + Guid.NewGuid().ToString("N"));
    private readonly ApkSigningKey _key;

    public ApkSaverTests()
    {
        Directory.CreateDirectory(_folder);
        _key = ApkSigningKey.LoadOrCreate(Path.Combine(_folder, "keys")).Unwrap();
    }

    public void Dispose()
    {
        _key.Dispose();
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    private string Write(string name, byte[] bytes)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    private string Source() => Write("source.apk", ApkTestPackage.Build(
        ("AndroidManifest.xml", ApkTestPackage.Bytes(300, 1), false),
        (Library, ApkTestPackage.Bytes(5000, 2), false),
        (Metadata, ApkTestPackage.Bytes(9000, 3), true),
        (Asset, ApkTestPackage.Bytes(7000, 4), false),
        ("assets/other.txt", ApkTestPackage.Bytes(2000, 5), true),
        ("META-INF/CERT.SF", ApkTestPackage.Bytes(10, 6), false),
        ("META-INF/MANIFEST.MF", ApkTestPackage.Bytes(10, 7), false),
        ("META-INF/CERT.RSA", ApkTestPackage.Bytes(10, 8), false),
        (Dex, ApkTestPackage.Bytes(3000, 9), false)));

    private static ApkChanges Changes() => new(
        ApkTestPackage.Bytes(40000, 10),
        ApkTestPackage.Bytes(12000, 11),
        new Dictionary<string, byte[]> { [Asset] = ApkTestPackage.Bytes(7100, 12) });

    private string Save(string source, ApkChanges changes, string name = "out.apk")
    {
        string output = Path.Combine(_folder, name);
        var saved = ApkSaver.Save(source, output, changes, _key);
        Assert.True(saved.IsOk, saved.Error);
        return output;
    }

    [Fact]
    public void Save_writes_a_package_that_verifies_under_all_three_schemes()
    {
        string output = Save(Source(), Changes());
        var status = ApkSignatureVerifier.Verify(output).Unwrap();
        Assert.True(status.Complete, status.Problem);
    }

    [Fact]
    public void Save_keeps_untouched_entries_byte_for_byte()
    {
        string source = Source();
        string output = Save(source, Changes());
        byte[] original = File.ReadAllBytes(source), saved = File.ReadAllBytes(output);
        var before = ApkTestPackage.Entries(original).ToDictionary(entry => entry.Name);
        var after = ApkTestPackage.Entries(saved).ToDictionary(entry => entry.Name);
        foreach (string name in new[] { "AndroidManifest.xml", "assets/other.txt", Dex })
        {
            var from = before[name];
            var to = after[name];
            Assert.Equal(from.Method, to.Method);
            Assert.Equal(from.Size, to.Size);
            Assert.True(original.AsSpan((int)from.DataOffset, (int)from.CompressedSize).SequenceEqual(saved.AsSpan((int)to.DataOffset, (int)to.CompressedSize)), name);
        }
    }

    [Fact]
    public void Save_replaces_the_library_metadata_and_asset()
    {
        string output = Save(Source(), Changes());
        Assert.Equal(ApkTestPackage.Bytes(40000, 10), ApkTestPackage.ReadEntry(output, Library));
        Assert.Equal(ApkTestPackage.Bytes(12000, 11), ApkTestPackage.ReadEntry(output, Metadata));
        Assert.Equal(ApkTestPackage.Bytes(7100, 12), ApkTestPackage.ReadEntry(output, Asset));
    }

    [Fact]
    public void Save_aligns_the_stored_library_to_16_kb_and_other_stored_entries_to_4_bytes()
    {
        string output = Save(Source(), Changes());
        var entries = ApkTestPackage.Entries(File.ReadAllBytes(output));
        var library = entries.Single(entry => entry.Name == Library);
        Assert.Equal((ushort)0, library.Method);
        Assert.Equal(0, library.DataOffset % 16384);
        foreach (var entry in entries.Where(entry => entry.Method == 0))
            Assert.Equal(0, entry.DataOffset % 4);
    }

    [Fact]
    public void Save_keeps_deflated_entries_deflated()
    {
        string output = Save(Source(), Changes());
        var entries = ApkTestPackage.Entries(File.ReadAllBytes(output)).ToDictionary(entry => entry.Name);
        Assert.Equal((ushort)8, entries["assets/other.txt"].Method);
        Assert.Equal((ushort)8, entries[Metadata].Method);
        Assert.True(entries[Metadata].CompressedSize < entries[Metadata].Size);
    }

    [Fact]
    public void Save_writes_the_manifest_files_before_the_other_entries()
    {
        string output = Save(Source(), Changes());
        var names = ApkTestPackage.Entries(File.ReadAllBytes(output)).Select(entry => entry.Name).ToList();
        Assert.Equal(new[] { "META-INF/MANIFEST.MF", "META-INF/CERT.SF", "META-INF/CERT.RSA" }, names.Take(3));
    }

    [Fact]
    public void Save_replaces_old_signature_files_with_new_ones()
    {
        string output = Save(Source(), Changes());
        var names = ApkTestPackage.Entries(File.ReadAllBytes(output)).Select(entry => entry.Name).ToList();
        Assert.Single(names, name => name == "META-INF/CERT.SF");
        Assert.Single(names, name => name == "META-INF/CERT.RSA");
        Assert.Single(names, name => name == "META-INF/MANIFEST.MF");
    }

    [Fact]
    public void Save_refuses_to_write_over_the_source()
    {
        string source = Source();
        var result = ApkSaver.Save(source, source, new ApkChanges(null, null), _key);
        Assert.False(result.IsOk);
        Assert.Equal("the new package must be a different file", result.Error);
    }

    [Fact]
    public void Save_fails_when_the_package_has_no_metadata()
    {
        string source = Write("nometa.apk", ApkTestPackage.Build((Library, ApkTestPackage.Bytes(100, 1), false)));
        var result = ApkSaver.Save(source, Path.Combine(_folder, "out.apk"), new ApkChanges(null, [1, 2, 3]), _key);
        Assert.False(result.IsOk);
        Assert.Equal("the package has no global-metadata.dat", result.Error);
        Assert.False(File.Exists(Path.Combine(_folder, "out.apk")));
    }

    [Fact]
    public void Save_adds_entries_that_the_package_does_not_have()
    {
        const string added = "assets/bin/Data/ScriptingAssemblies.json";
        var changes = new ApkChanges(Assets: new Dictionary<string, byte[]> { [added] = "{}"u8.ToArray() });
        string output = Save(Source(), changes);
        Assert.Equal("{}"u8.ToArray(), ApkTestPackage.ReadEntry(output, added));
        var status = ApkSignatureVerifier.Verify(output).Unwrap();
        Assert.True(status.Complete, status.Problem);
        var names = ApkTestPackage.Entries(File.ReadAllBytes(output)).Select(entry => entry.Name).ToList();
        Assert.Equal(new[] { "META-INF/MANIFEST.MF", "META-INF/CERT.SF", "META-INF/CERT.RSA" }, names.Take(3));
    }

    [Fact]
    public void Save_refuses_to_replace_or_add_a_meta_inf_entry()
    {
        var result = ApkSaver.Save(Source(), Path.Combine(_folder, "out.apk"), new ApkChanges(Assets: new Dictionary<string, byte[]> { ["META-INF/CERT.SF"] = [1] }), _key);
        Assert.False(result.IsOk);
        Assert.StartsWith("META-INF/CERT.SF is in META-INF", result.Error);
    }

    [Fact]
    public void Save_with_no_changes_signs_the_package_again()
    {
        string output = Save(Source(), new ApkChanges());
        Assert.True(ApkSignatureVerifier.Verify(output).Unwrap().Complete);
        Assert.Equal(ApkTestPackage.Bytes(3000, 9), ApkTestPackage.ReadEntry(output, Dex));
    }

    [Fact]
    public void Verify_rejects_a_package_whose_entry_was_changed_after_saving()
    {
        string output = Save(Source(), Changes());
        byte[] bytes = File.ReadAllBytes(output);
        var entry = ApkTestPackage.Entries(bytes).Single(item => item.Name == Dex);
        bytes[entry.DataOffset + 10] ^= 0xFF;
        File.WriteAllBytes(output, bytes);
        var status = ApkSignatureVerifier.Verify(output).Unwrap();
        Assert.False(status.Complete);
        Assert.False(status.V1);
        Assert.False(status.V2);
        Assert.False(status.V3);
        Assert.NotNull(status.Problem);
    }

    [Fact]
    public void Verify_reports_an_unsigned_package()
    {
        string source = Source();
        var status = ApkSignatureVerifier.Verify(source).Unwrap();
        Assert.False(status.V2);
        Assert.False(status.V3);
        Assert.False(status.Complete);
    }

    private string Wrapped(string container) => Write("wrapped.apk", ApkTestPackage.Build(
        ("AndroidManifest.xml", ApkTestPackage.Bytes(300, 1), false),
        (container, ApkTestPackage.Build(
            ("libmenu.so", ApkTestPackage.Bytes(5000, 2), true),
            ("menu.js", ApkTestPackage.Bytes(900, 3), true),
            ("sound.pcm", ApkTestPackage.Bytes(700, 4), false)), true)));

    [Fact]
    public void Save_replaces_a_library_inside_a_nested_zip()
    {
        byte[] library = ApkTestPackage.Bytes(6000, 5);
        string output = Save(Wrapped("assets/payload.zip"), new ApkChanges(library, LibraryEntry: "assets/payload.zip/libmenu.so"));

        Assert.Equal(new[] { "AndroidManifest.xml", "assets/payload.zip" }, ApkTestPackage.Entries(File.ReadAllBytes(output)).Select(entry => entry.Name).Where(name => !name.StartsWith("META-INF/", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        string payload = Write("payload.zip", ApkTestPackage.ReadEntry(output, "assets/payload.zip"));
        Assert.Equal(library, ApkTestPackage.ReadEntry(payload, "libmenu.so"));
        Assert.Equal(ApkTestPackage.Bytes(900, 3), ApkTestPackage.ReadEntry(payload, "menu.js"));
        Assert.Equal(0, ApkTestPackage.Entries(File.ReadAllBytes(payload)).Single(entry => entry.Name == "sound.pcm").Method);
    }

    [Fact]
    public void Save_refuses_a_library_inside_a_nested_apk()
    {
        string output = Path.Combine(_folder, "out.apk");
        var saved = ApkSaver.Save(Wrapped("config.apk"), output, new ApkChanges(ApkTestPackage.Bytes(6000, 5), LibraryEntry: "config.apk/libmenu.so"), _key);

        Assert.False(saved.IsOk);
        Assert.Contains("config.apk", saved.Error, StringComparison.Ordinal);
        Assert.False(File.Exists(output));
    }
}
