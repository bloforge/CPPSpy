using CppSpy.Core.Explorer;
using CppSpy.Core.Packages;

namespace CppSpy.Core.Tests;

public class PackageNodesTests
{
    private static readonly PackageFile[] Files =
    [
        new("classes.dex", 2048),
        new("assets/payload.zip", 5 << 20),
        new("assets/payload.zip/menu.js", 12),
        new("assets/a.txt", 1),
    ];

    [Fact]
    public void Folders_come_before_files()
    {
        var root = PackageNodes.Group(Files).LoadChildren();
        Assert.Equal(["assets", "classes.dex"], root.Select(node => node.Title));
        Assert.Equal("2.0 KB", root[1].Detail);
        Assert.Equal(Files[0], root[1].Tag);
        Assert.Null(root[0].Tag);
    }

    [Fact]
    public void A_nested_zip_is_one_folder_that_can_still_be_saved()
    {
        var assets = PackageNodes.Group(Files).LoadChildren()[0].LoadChildren();
        Assert.Equal(["payload.zip", "a.txt"], assets.Select(node => node.Title));
        Assert.Equal(Files[1], assets[0].Tag);
        Assert.Equal(["menu.js"], assets[0].LoadChildren().Select(node => node.Title));
    }
}
