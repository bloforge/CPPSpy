using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class Il2CppLocatorTests
{
    [Fact]
    public void MetadataIsFoundInTheBaseFolderNextToAnExtractedSplit()
    {
        string root = Directory.CreateTempSubdirectory("cppspy-split").FullName;
        string library = Path.Combine(root, "config.arm64_v8a", "lib", "arm64-v8a", "libil2cpp.so");
        string metadata = Path.Combine(root, "base", "assets", "bin", "Data", "Managed", "Metadata", "global-metadata.dat");
        Directory.CreateDirectory(Path.GetDirectoryName(library)!);
        Directory.CreateDirectory(Path.GetDirectoryName(metadata)!);
        File.WriteAllBytes(library, [1]);
        File.WriteAllBytes(metadata, [2]);

        Assert.Equal(metadata, Il2CppLocator.FindMetadata(library));
    }

    [Fact]
    public void FoldersNextToAPlainGameAreNotSearched()
    {
        string root = Directory.CreateTempSubdirectory("cppspy-plain").FullName;
        string library = Path.Combine(root, "game", "lib", "arm64-v8a", "libil2cpp.so");
        string other = Path.Combine(root, "other", "assets", "bin", "Data", "Managed", "Metadata", "global-metadata.dat");
        Directory.CreateDirectory(Path.GetDirectoryName(library)!);
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        File.WriteAllBytes(library, [1]);
        File.WriteAllBytes(other, [2]);

        Assert.Null(Il2CppLocator.FindMetadata(library));
    }

    [Fact]
    public void EveryCandidatePathIsTriedOnce()
    {
        var paths = Il2CppLocator.CandidatePaths(Path.Combine(Path.GetTempPath(), "game", "lib", "arm64-v8a", "libil2cpp.so")).ToList();

        Assert.Equal(paths.Count, paths.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Path.Combine(Path.GetTempPath(), "game", "lib", "arm64-v8a", "global-metadata.dat"), paths[0]);
    }
}
