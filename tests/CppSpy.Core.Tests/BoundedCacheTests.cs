using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class BoundedCacheTests
{
    [Fact]
    public void CountNeverExceedsCapacity()
    {
        var cache = new BoundedCache<int, string>(3);
        for (int i = 0; i < 10; i++) cache.GetOrAdd(i, key => key.ToString());
        Assert.Equal(3, cache.Count);
        Assert.True(cache.Contains(9));
        Assert.False(cache.Contains(0));
    }

    [Fact]
    public void EvictsLeastRecentlyUsedEntry()
    {
        var cache = new BoundedCache<int, string>(2);
        cache.GetOrAdd(1, key => "one");
        cache.GetOrAdd(2, key => "two");
        cache.GetOrAdd(1, key => "unused");
        cache.GetOrAdd(3, key => "three");
        Assert.True(cache.Contains(1));
        Assert.False(cache.Contains(2));
        Assert.True(cache.Contains(3));
    }

    [Fact]
    public void ExistingKeyReturnsStoredValueWithoutCreating()
    {
        var cache = new BoundedCache<int, string>(4);
        cache.GetOrAdd(7, key => "first");
        int creations = 0;
        string value = cache.GetOrAdd(7, key => { creations++; return "second"; });
        Assert.Equal("first", value);
        Assert.Equal(0, creations);
    }

    [Fact]
    public void ClearRemovesEveryEntry()
    {
        var cache = new BoundedCache<ulong, int>(8);
        cache.GetOrAdd(0x1000UL, key => 1);
        cache.GetOrAdd(0x2000UL, key => 2);
        cache.Clear();
        Assert.Equal(0, cache.Count);
        Assert.False(cache.Contains(0x1000UL));
    }
}
