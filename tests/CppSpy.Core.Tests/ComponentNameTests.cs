using CppSpy.Core.Assets;
using static CppSpy.Core.Tests.AssetTestFiles;

namespace CppSpy.Core.Tests;

public class ComponentNameTests
{
    private static byte[] GameObject(string name) =>
        new Writer().I32(1).I32(0).I64(2).I32(0).Prefixed(name).Pad4().ToArray();

    private static byte[] Component(int fileId, long pathId) =>
        new Writer().I32(fileId).I64(pathId).Zeros(32).ToArray();

    private static SerializedFile Open(params (long PathId, int TypeIndex, byte[] Payload)[] objects) =>
        SerializedFile.Open(BuildSerialized(17, [(1, false), (4, false), (21, false)], objects)).Value!;

    [Fact]
    public void NamesAComponentAfterItsGameObject()
    {
        var file = Open((1, 0, GameObject("Hull")), (2, 1, Component(0, 1)));

        Assert.Equal("Hull", file.ObjectName(file.ObjectsByPathId[2]));
    }

    [Fact]
    public void LeavesAComponentNameEmptyWhenItsGameObjectIsMissing()
    {
        var file = Open((1, 0, GameObject("Hull")), (2, 1, Component(0, 99)));

        Assert.Equal(string.Empty, file.ObjectName(file.ObjectsByPathId[2]));
    }

    [Fact]
    public void LeavesAComponentNameEmptyWhenItsGameObjectIsInAnotherFile()
    {
        var file = Open((1, 0, GameObject("Hull")), (2, 1, Component(1, 1)));

        Assert.Equal(string.Empty, file.ObjectName(file.ObjectsByPathId[2]));
    }

    [Fact]
    public void LeavesAComponentNameEmptyWhenThePointerTargetIsNotAGameObject()
    {
        var file = Open((1, 2, new Writer().Prefixed("Material").Pad4().ToArray()), (2, 1, Component(0, 1)));

        Assert.Equal(string.Empty, file.ObjectName(file.ObjectsByPathId[2]));
    }

    [Fact]
    public void KeepsTheOwnNameOfAMaterial()
    {
        var file = Open((1, 0, GameObject("Hull")), (3, 2, new Writer().Prefixed("Paint").Pad4().ToArray()));

        Assert.Equal("Paint", file.ObjectName(file.ObjectsByPathId[3]));
    }
}
