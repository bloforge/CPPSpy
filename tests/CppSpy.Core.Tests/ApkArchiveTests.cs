using System.IO.Compression;
using CppSpy.Core.Il2Cpp;
using CppSpy.Core.Packages;

namespace CppSpy.Core.Tests;

public class ApkArchiveTests
{
    private static readonly byte[] Il2CppBytes = "il2cpp-library"u8.ToArray();
    private static readonly byte[] MetadataBytes = "metadata-bytes"u8.ToArray();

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

    private static byte[] SplitBundle() =>
        Zip(
            ("base.apk", Zip(("AndroidManifest.xml", "manifest"u8.ToArray()))),
            ("config.arm64_v8a.apk", Zip(
                ("lib/arm64-v8a/libil2cpp.so", Il2CppBytes),
                ("assets/bin/Data/Managed/Metadata/global-metadata.dat", MetadataBytes))));

    private static string WriteTemp(byte[] bytes, string extension)
    {
        string directory = Directory.CreateTempSubdirectory("cppspy-apk").FullName;
        string path = Path.Combine(directory, "game" + extension);
        File.WriteAllBytes(path, bytes);
        return path;
    }

    [Theory]
    [InlineData("game.xapk", true)]
    [InlineData("game.apks", true)]
    [InlineData("game.apkm", true)]
    [InlineData("game.APK", true)]
    [InlineData("game.so", false)]
    [InlineData("game.obb", false)]
    public void BundleExtensionsAreArchives(string path, bool expected) =>
        Assert.Equal(expected, ApkArchive.IsArchivePath(path));

    [Fact]
    public void NativeLibrariesIncludeSplitApkEntriesWithContainerPrefix()
    {
        string path = WriteTemp(SplitBundle(), ".xapk");
        using var archive = ApkArchive.Open(path).Value!;

        Assert.Equal(new[] { "config.arm64_v8a.apk/lib/arm64-v8a/libil2cpp.so" }, archive.NativeLibraries());
        Assert.Equal("config.arm64_v8a.apk/lib/arm64-v8a/libil2cpp.so", archive.DefaultLibrary());
    }

    [Fact]
    public void ReadReturnsNestedLibraryBytes()
    {
        string path = WriteTemp(SplitBundle(), ".apks");
        using var archive = ApkArchive.Open(path).Value!;

        var read = archive.Read("config.arm64_v8a.apk/lib/arm64-v8a/libil2cpp.so");
        Assert.True(read.IsOk);
        Assert.Equal(Il2CppBytes, read.Value);
    }

    [Fact]
    public void MetadataEntryFindsNestedMetadata()
    {
        string path = WriteTemp(SplitBundle(), ".apkm");
        using var archive = ApkArchive.Open(path).Value!;

        string? entry = archive.MetadataEntry();
        Assert.Equal("config.arm64_v8a.apk/assets/bin/Data/Managed/Metadata/global-metadata.dat", entry);
        Assert.Equal(MetadataBytes, archive.Read(entry!).Value);
    }

    [Fact]
    public void TheArm64Il2CppLibraryIsPickedOverX86()
    {
        byte[] bundle = Zip(
            ("split_config.arm64_v8a.apk", Zip(("lib/arm64-v8a/libil2cpp.so", Il2CppBytes))),
            ("split_config.x86_64.apk", Zip(("lib/x86_64/libil2cpp.so", Il2CppBytes))));
        string path = WriteTemp(bundle, ".xapk");
        using var archive = ApkArchive.Open(path).Value!;

        Assert.Equal(2, archive.NativeLibraries().Count);
        Assert.Equal("split_config.arm64_v8a.apk/lib/arm64-v8a/libil2cpp.so", archive.DefaultLibrary());
    }

    [Fact]
    public void TwoArm64Il2CppLibrariesNeedAChoice()
    {
        byte[] bundle = Zip(
            ("lib/arm64-v8a/libil2cpp.so", Il2CppBytes),
            ("assets/lib/arm64-v8a/libil2cpp.so", Il2CppBytes));
        string path = WriteTemp(bundle, ".apk");
        using var archive = ApkArchive.Open(path).Value!;

        Assert.Null(archive.DefaultLibrary());
    }

    [Fact]
    public void X86LibraryIsListedForTheElmGate()
    {
        string path = WriteTemp(Zip(("lib/x86_64/libil2cpp.so", Il2CppBytes)), ".apk");
        using var archive = ApkArchive.Open(path).Value!;

        Assert.Equal(new[] { "lib/x86_64/libil2cpp.so" }, archive.NativeLibraries());
    }

    [Fact]
    public void CorruptNestedContainerIsSkippedWithAFailure()
    {
        byte[] bundle = Zip(
            ("broken.apk", "not a zip file at all"u8.ToArray()),
            ("config.arm64_v8a.apk", Zip(("lib/arm64-v8a/libil2cpp.so", Il2CppBytes))));
        string path = WriteTemp(bundle, ".xapk");
        using var archive = ApkArchive.Open(path).Value!;

        Assert.Equal(new[] { "config.arm64_v8a.apk/lib/arm64-v8a/libil2cpp.so" }, archive.NativeLibraries());
        Assert.False(archive.Read("broken.apk/lib/arm64-v8a/libil2cpp.so").IsOk);
    }

    [Fact]
    public void MissingNestedEntryFails()
    {
        string path = WriteTemp(SplitBundle(), ".xapk");
        using var archive = ApkArchive.Open(path).Value!;

        Assert.False(archive.Read("config.arm64_v8a.apk/lib/arm64-v8a/libmissing.so").IsOk);
        Assert.False(archive.Read("nothere.apk/lib/arm64-v8a/libil2cpp.so").IsOk);
    }

    [Fact]
    public void OpenFailsForBytesThatAreNotAZip()
    {
        string path = WriteTemp("plain text"u8.ToArray(), ".xapk");

        Assert.False(ApkArchive.Open(path).IsOk);
    }

    [Fact]
    public void LibraryOutsideAnAbiFolderIsFoundInsideANestedZip()
    {
        byte[] package = Zip(("assets/payload.zip", Zip(("boot.sh", "#!/system/bin/sh"u8.ToArray()), ("libmenu.so", Elf(183)), ("inject", Elf(183)))));
        using var archive = ApkArchive.Open(WriteTemp(package, ".apk")).Value!;

        Assert.Equal(new[] { "assets/payload.zip/libmenu.so" }, archive.NativeLibraries());
        Assert.Equal("assets/payload.zip/libmenu.so", archive.DefaultLibrary());
    }

    [Fact]
    public void LooseFilesThatAreNot64BitLibrariesAreIgnored()
    {
        byte[] package = Zip(("assets/libtext.so", "not a library, only a name"u8.ToArray()), ("assets/libold.so", Elf(40)), ("assets/libshort.so", new byte[4]));
        using var archive = ApkArchive.Open(WriteTemp(package, ".apk")).Value!;

        Assert.Empty(archive.NativeLibraries());
    }

    [Fact]
    public void ProgramWithoutAnExtensionIsUsedWhenThereIsNoLibrary()
    {
        byte[] package = Zip(("assets/readme", "plain text in a package file"u8.ToArray()), ("assets/server", Elf(183)));
        using var archive = ApkArchive.Open(WriteTemp(package, ".apk")).Value!;

        Assert.Equal("assets/server", archive.DefaultLibrary());
    }

    [Fact]
    public void LooseIl2CppLibraryIsPickedOverOthers()
    {
        byte[] package = Zip(("lib/arm64-v8a/libmain.so", Il2CppBytes), ("assets/libil2cpp.so", Elf(183)));
        using var archive = ApkArchive.Open(WriteTemp(package, ".apk")).Value!;

        Assert.Equal("assets/libil2cpp.so", archive.DefaultLibrary());
    }

    [Fact]
    public void FilesListNestedEntriesWithTheirSizes()
    {
        byte[] nested = Zip(("menu.js", new byte[12]), ("sounds/", []));
        using var archive = ApkArchive.Open(WriteTemp(Zip(("assets/payload.zip", nested)), ".apk")).Value!;

        Assert.Equal(new[] { new PackageFile("assets/payload.zip", nested.Length), new PackageFile("assets/payload.zip/menu.js", 12) }, archive.Files());
    }

    [Fact]
    public void ContainerOfSplitsANestedName()
    {
        using var archive = ApkArchive.Open(WriteTemp(Zip(("assets/a.txt", new byte[1]), ("assets/payload.zip", Zip(("bin/x.so", new byte[1])))), ".apk")).Value!;

        Assert.Equal(("assets/payload.zip", "bin/x.so"), archive.ContainerOf("assets/payload.zip/bin/x.so"));
        Assert.Null(archive.ContainerOf("assets/a.txt"));
        Assert.Null(archive.ContainerOf("assets/payload.zip/missing.so"));
    }

    private static byte[] Elf(ushort machine) => ElfMachineTests.MakeElf(machine, 0x403);

    [Fact]
    public void CopyToWritesANestedEntry()
    {
        using var archive = ApkArchive.Open(WriteTemp(SplitBundle(), ".xapk")).Value!;
        using var target = new MemoryStream();

        Assert.True(archive.CopyTo("config.arm64_v8a.apk/lib/arm64-v8a/libil2cpp.so", target).IsOk);
        Assert.Equal(Il2CppBytes, target.ToArray());
        Assert.False(archive.CopyTo("config.arm64_v8a.apk/lib/missing.so", target).IsOk);
    }

    [Fact]
    public void LibrariesAreNotLookedForInsideAnObb()
    {
        byte[] bundle = Zip(("main.1.com.example.obb", Zip(("libextra.so", Elf(183)))), ("config.arm64_v8a.apk", Zip(("lib/arm64-v8a/libil2cpp.so", Il2CppBytes))));
        using var archive = ApkArchive.Open(WriteTemp(bundle, ".xapk")).Value!;

        Assert.Equal(new[] { "config.arm64_v8a.apk/lib/arm64-v8a/libil2cpp.so" }, archive.NativeLibraries());
    }

    [Fact]
    public void MetadataInAnApkIsFoundBeforeAnObb()
    {
        const string metadata = "assets/bin/Data/Managed/Metadata/global-metadata.dat";
        byte[] bundle = Zip(("main.1.com.example.obb", Zip((metadata, MetadataBytes))), ("base.apk", Zip((metadata, MetadataBytes))));
        using var archive = ApkArchive.Open(WriteTemp(bundle, ".xapk")).Value!;

        Assert.Equal("base.apk/" + metadata, archive.MetadataEntry());
    }
}
