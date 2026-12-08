using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class BuildScenesTests
{
    [Fact]
    public void ReadsScenePathsInBuildOrderWithNamesAndLevelFiles()
    {
        var data = new Writer().I32(2).Prefixed("Assets/Scenes/Main Menu.unity").Prefixed("Assets/Scenes/Level.unity").ToArray();

        var scenes = BuildScenes.Parse(data, true).Value!;

        Assert.Equal(["Main Menu", "Level"], scenes.Select(scene => scene.Name));
        Assert.Equal(["level0", "level1"], scenes.Select(scene => scene.LevelFile));
        Assert.Equal(1, scenes[1].Index);
    }

    [Fact]
    public void BackslashPathsGiveTheSameName()
    {
        var data = new Writer().I32(1).Prefixed("Assets\\Scenes\\Boot.unity").ToArray();

        Assert.Equal("Boot", BuildScenes.Parse(data, true).Value![0].Name);
    }

    [Fact]
    public void SceneCountBeyondTheObjectFails()
    {
        var data = new Writer().I32(5000).ToArray();

        Assert.False(BuildScenes.Parse(data, true).IsOk);
    }

    [Fact]
    public void TruncatedPathFails()
    {
        var data = new Writer().I32(1).I32(40).Str("short").ToArray();

        Assert.False(BuildScenes.Parse(data, true).IsOk);
    }

    [Fact]
    public void EmptyListIsValid()
    {
        Assert.Empty(BuildScenes.Parse(new Writer().I32(0).ToArray(), true).Value!);
    }
}
