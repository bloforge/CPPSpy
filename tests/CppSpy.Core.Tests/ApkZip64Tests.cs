using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using CppSpy.Core.Assets;
using CppSpy.Core.Scripting.Apk;

namespace CppSpy.Core.Tests;

public class ApkZip64Tests : IDisposable
{
    private const string Library = "lib/arm64-v8a/libil2cpp.so";
    private const string Metadata = "assets/bin/Data/Managed/Metadata/global-metadata.dat";
    private const string Asset = "assets/bin/Data/level0";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "cppspy-zip64-" + Guid.NewGuid().ToString("N"));
    private readonly ApkSigningKey _key;

    public ApkZip64Tests()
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
        ("META-INF/CERT.SF", ApkTestPackage.Bytes(10, 6), false),
        ("META-INF/MANIFEST.MF", ApkTestPackage.Bytes(10, 7), false),
        ("META-INF/CERT.RSA", ApkTestPackage.Bytes(10, 8), false)));

    private string Output(string name) => Path.Combine(_folder, name);

    private string ForcedZip64(string source, string name, IReadOnlyDictionary<string, string>? replacements = null)
    {
        string output = Output(name);
        var written = ApkRewriter.Write(source, output, replacements ?? new Dictionary<string, string>(), forceZip64: true);
        Assert.True(written.IsOk, written.Error);
        return output;
    }

    [Fact]
    public void ForcedZip64PackageOpensWithEveryFileIntact()
    {
        string output = ForcedZip64(Source(), "forced.apk");
        using var source = ZipFile.OpenRead(Source());
        using var zip = ZipFile.OpenRead(output);
        Assert.Equal(source.Entries.Where(entry => !entry.FullName.StartsWith("META-INF/", StringComparison.Ordinal)).Select(entry => entry.FullName),
            zip.Entries.Where(entry => !entry.FullName.StartsWith("META-INF/", StringComparison.Ordinal)).Select(entry => entry.FullName));
        foreach (var entry in source.Entries.Where(entry => !entry.FullName.StartsWith("META-INF/", StringComparison.Ordinal)))
        {
            using var expected = new MemoryStream();
            using var actual = new MemoryStream();
            using (var stream = entry.Open()) stream.CopyTo(expected);
            using (var stream = zip.GetEntry(entry.FullName)!.Open()) stream.CopyTo(actual);
            Assert.Equal(expected.ToArray(), actual.ToArray());
        }
    }

    [Fact]
    public void ForcedZip64PackageEndsWithRecordAndLocatorAndSentinelFields()
    {
        byte[] bytes = File.ReadAllBytes(ForcedZip64(Source(), "forced.apk"));
        int end = bytes.Length - 22;
        Assert.Equal(0x06054B50u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end)));
        Assert.Equal(0xFFFF, BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(end + 10)));
        Assert.Equal(uint.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end + 12)));
        Assert.Equal(uint.MaxValue, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(end + 16)));

        int locator = end - Zip64Layout.LocatorSize;
        Assert.Equal(Zip64Layout.LocatorSignature, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(locator)));
        long recordOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan(locator + 8));
        Assert.Equal(Zip64Layout.RecordSignature, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)recordOffset)));
        Assert.Equal(4UL, BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan((int)recordOffset + 32)));
        long directoryStart = (long)BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan((int)recordOffset + Zip64Layout.RecordOffsetField));
        Assert.Equal((ulong)(recordOffset - directoryStart), BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan((int)recordOffset + 40)));
        long directoryOffset = (long)BinaryPrimitives.ReadUInt64LittleEndian(bytes.AsSpan((int)recordOffset + Zip64Layout.RecordOffsetField));
        Assert.Equal(0x02014B50u, BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)directoryOffset)));
    }

    [Fact]
    public void ZipEndReadsTheZip64OffsetFieldFromTheRecord()
    {
        string output = ForcedZip64(Source(), "forced.apk");
        using var file = File.OpenRead(output);
        var end = ZipEnd.Read(file).Value!;
        Assert.Equal(8, end.OffsetWidth);
        file.Position = file.Length - 22 - Zip64Layout.LocatorSize + Zip64Layout.LocatorRecordField;
        var recordOffset = new BinaryReader(file).ReadInt64();
        Assert.Equal(recordOffset + Zip64Layout.RecordOffsetField, end.OffsetField);
        Assert.Equal(4, end.Count);
        Assert.True(end.CdOffset < end.EndOffset);
    }

    [Fact]
    public void ZipEndRefusesALocatorInAFileTooSmallForTheRecord()
    {
        var bytes = new byte[Zip64Layout.LocatorSize + 22];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, Zip64Layout.LocatorSignature);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(Zip64Layout.LocatorSize), 0x06054B50);
        Assert.Equal("zip64 directory is out of range", ZipEnd.Read(new MemoryStream(bytes)).Error);
    }

    [Fact]
    public void PlainPackageKeepsTheThirtyTwoBitOffsetField()
    {
        using var file = File.OpenRead(Source());
        var end = ZipEnd.Read(file).Value!;
        Assert.Equal(4, end.OffsetWidth);
        Assert.Equal(end.EndOffset + 16, end.OffsetField);
    }

    [Fact]
    public void ReplacingAFileInsideAZip64PackageReadsBack()
    {
        string zip64 = ForcedZip64(Source(), "forced.apk");
        string replacement = Write("level.bin", "zip64 replacement"u8.ToArray());
        string output = Output("rewritten.apk");
        var written = ApkRewriter.Write(zip64, output, new Dictionary<string, string> { [Asset] = replacement });
        Assert.True(written.IsOk, written.Error);
        using var zip = ZipFile.OpenRead(output);
        using var reader = new StreamReader(zip.GetEntry(Asset)!.Open());
        Assert.Equal("zip64 replacement", reader.ReadToEnd());
    }

    [Fact]
    public void StoredLibraryStaysOnA16KbPageInsideAZip64Package()
    {
        byte[] bytes = File.ReadAllBytes(ForcedZip64(Source(), "forced.apk"));
        Assert.Equal(0, DataStart(bytes, Library) % 16384);
        Assert.Equal(0, DataStart(bytes, Asset) % 4);
    }

    [Fact]
    public void SavingAZip64PackageProducesAFullySignedPackage()
    {
        string source = ForcedZip64(Source(), "forced.apk");
        string output = Output("signed.apk");
        var saved = ApkSaver.Save(source, output, new ApkChanges(ApkTestPackage.Bytes(40000, 10), ApkTestPackage.Bytes(12000, 11)), _key);
        Assert.True(saved.IsOk, saved.Error);
        var status = ApkSignatureVerifier.Verify(output).Value!;
        Assert.True(status.Complete, status.Problem);
    }

    [Fact]
    public void SavingAnAddedAssetIntoAZip64PackageVerifies()
    {
        string source = ForcedZip64(Source(), "forced.apk");
        string output = Output("added.apk");
        var changes = new ApkChanges(Assets: new Dictionary<string, byte[]> { ["assets/bin/Data/ScriptingAssemblies.json"] = "{}"u8.ToArray() });
        var saved = ApkSaver.Save(source, output, changes, _key);
        Assert.True(saved.IsOk, saved.Error);
        Assert.True(ApkSignatureVerifier.Verify(output).Value!.Complete);
        using var zip = ZipFile.OpenRead(output);
        Assert.NotNull(zip.GetEntry("assets/bin/Data/ScriptingAssemblies.json"));
    }

    private static long DataStart(byte[] bytes, string name)
    {
        byte[] nameBytes = Encoding.UTF8.GetBytes(name);
        int at = -1;
        for (int i = 0; i + nameBytes.Length <= bytes.Length && at < 0; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(i)) != 0x04034B50u) continue;
            if (bytes.AsSpan(i + 30, nameBytes.Length).SequenceEqual(nameBytes)) at = i;
        }
        Assert.True(at >= 0, $"no local header for {name}");
        int nameLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 26));
        int extraLength = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(at + 28));
        return at + 30 + nameLength + extraLength;
    }
}
