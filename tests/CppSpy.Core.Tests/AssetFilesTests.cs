using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public sealed class AssetFilesTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("cppspy-assetfiles-").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private string Touch(string name)
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }

    [Fact]
    public void SplitPartsStartFromTheFirstPartWhicheverPartIsOpened()
    {
        string first = Touch("level0.split0");
        string second = Touch("level0.split1");
        string third = Touch("level0.split2");
        Assert.Equal([first, second, third], AssetFiles.SplitParts(second));
    }

    [Fact]
    public void SplitPartsKeepTheOpenedFileWhenTheFirstPartIsMissing()
    {
        string second = Touch("level0.split1");
        Assert.Equal([second], AssetFiles.SplitParts(second));
    }

    [Fact]
    public void SplitPartsKeepAPlainFile()
    {
        string plain = Touch("sharedassets0.assets");
        Assert.Equal([plain], AssetFiles.SplitParts(plain));
    }
}
