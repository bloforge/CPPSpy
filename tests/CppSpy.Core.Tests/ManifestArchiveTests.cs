using System.IO.Compression;
using CppSpy.Core.Manifest;
using static CppSpy.Core.Tests.AxmlTestBuilder;

namespace CppSpy.Core.Tests;

public class ManifestArchiveTests
{
    private static readonly byte[] Manifest = Build(Pool(false, "manifest"), ElementStart(NoIndex, 0), ElementEnd(NoIndex, 0));

    private static byte[] Zip(params (string Name, byte[] Data)[] entries)
    {
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, data) in entries)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(data);
            }
        return memory.ToArray();
    }

    private static string WriteTemp(byte[] bytes)
    {
        string path = Path.Combine(Directory.CreateTempSubdirectory("cppspy-manifest").FullName, "game.xapk");
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Fact]
    public void ReadsTheManifestOfTheBaseApkInsideASplitBundle()
    {
        string path = WriteTemp(Zip(
            ("config.arm64_v8a.apk", Zip(("AndroidManifest.xml", [0x03, 0x00, 0x08, 0x00, 0, 0, 0, 0]))),
            ("base.apk", Zip(("AndroidManifest.xml", Manifest))),
            ("manifest.json", "{}"u8.ToArray())));

        var result = ManifestXml.ReadBinary(path);

        Assert.True(result.IsOk, result.Error);
        Assert.Equal(Manifest, result.Value);
    }

    [Fact]
    public void ThePackageApkOfAnXapkIsReadBeforeItsConfigSplits()
    {
        string path = WriteTemp(Zip(
            ("config.arm64_v8a.apk", Zip(("AndroidManifest.xml", [0x03, 0x00, 0x08, 0x00, 0, 0, 0, 0]))),
            ("net.example.game.apk", Zip(("AndroidManifest.xml", Manifest)))));

        Assert.Equal(Manifest, ManifestXml.ReadBinary(path).Value);
    }

    [Fact]
    public void ReadsTheBaseMasterSplitOfAnApksSet()
    {
        string path = WriteTemp(Zip(
            ("toc.pb", [1]),
            ("splits/base-arm64_v8a.apk", Zip(("AndroidManifest.xml", [0x03, 0x00, 0x08, 0x00, 0, 0, 0, 0]))),
            ("splits/base-master.apk", Zip(("AndroidManifest.xml", Manifest)))));

        Assert.Equal(Manifest, ManifestXml.ReadBinary(path).Value);
    }

    [Fact]
    public void SaysThatAnAabManifestIsProtobuf()
    {
        string path = WriteTemp(Zip(("base/manifest/AndroidManifest.xml", [0x0A, 0x02, 0x08, 0x01])));

        Assert.Equal("the aab manifest is protobuf, so it cannot be shown", ManifestXml.ReadBinary(path).Error);
    }

    [Fact]
    public void SaysWhenNoApkInsideHasAManifest()
    {
        string path = WriteTemp(Zip(("base.apk", Zip(("classes.dex", [1, 2, 3])))));

        Assert.StartsWith("no AndroidManifest.xml in", ManifestXml.ReadBinary(path).Error);
    }
}
