using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class GltfMatricesTests
{
    [Fact]
    public void RowsBecomeColumnsWithXMirrored()
    {
        float[] unity = [1, 2, 3, 10, 4, 5, 6, 20, 7, 8, 9, 30, 0, 0, 0, 1];

        Assert.Equal([1, -4, -7, 0, -2, 5, 8, 0, -3, 6, 9, 0, -10, 20, 30, 1], GltfMatrices.FromUnity(unity));
    }
}
