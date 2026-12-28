using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class CustomAttributeImageTests
{
    private static ImageDef Image(int start, uint count) => new(0, 0, 0, 0, 0, 0, -1, 0, start, count);

    [Fact]
    public void ImageEntriesKeepEachImageToItsOwnRange()
    {
        var entries = CustomAttributeAnalyzer.ImageEntries([Image(0, 2), Image(2, 1), Image(3, 0)], 3).ToList();
        Assert.Equal([(0, 0), (0, 1), (1, 2)], entries);
    }

    [Fact]
    public void ImageEntriesSkipRangesPastTheTable()
    {
        var entries = CustomAttributeAnalyzer.ImageEntries([Image(1, 5), Image(-1, 1), Image(0, 1)], 3).ToList();
        Assert.Equal([(2, 0)], entries);
    }
}
