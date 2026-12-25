using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class AddressGroupTests
{
    [Fact]
    public void GroupsItemsByAddressInOrder()
    {
        var map = new Dictionary<ulong, List<int>>();
        var seen = new HashSet<(ulong, int)>();
        Il2CppProgram.AddAt(map, seen, 0x1000, 3, 3);
        Il2CppProgram.AddAt(map, seen, 0x2000, 4, 4);
        Il2CppProgram.AddAt(map, seen, 0x1000, 1, 1);
        Assert.Equal([3, 1], map[0x1000]);
        Assert.Equal([4], map[0x2000]);
    }

    [Fact]
    public void SkipsTheSameKeyAtTheSameAddress()
    {
        var map = new Dictionary<ulong, List<string>>();
        var seen = new HashSet<(ulong, int)>();
        Il2CppProgram.AddAt(map, seen, 0x1000, 7, "first");
        Il2CppProgram.AddAt(map, seen, 0x1000, 7, "again");
        Il2CppProgram.AddAt(map, seen, 0x2000, 7, "elsewhere");
        Assert.Equal(["first"], map[0x1000]);
        Assert.Equal(["elsewhere"], map[0x2000]);
    }

    [Fact]
    public void KeepsManyKeysSharingOneAddress()
    {
        var map = new Dictionary<ulong, List<int>>();
        var seen = new HashSet<(ulong, int)>();
        for (int i = 0; i < 50_000; i++) Il2CppProgram.AddAt(map, seen, 0x1000, i, i);
        for (int i = 0; i < 50_000; i++) Il2CppProgram.AddAt(map, seen, 0x1000, i, -1);
        Assert.Equal(50_000, map[0x1000].Count);
        Assert.DoesNotContain(-1, map[0x1000]);
    }
}
