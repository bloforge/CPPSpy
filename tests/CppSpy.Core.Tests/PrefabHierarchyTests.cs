using System.Numerics;
using CppSpy.Core.Assets;

namespace CppSpy.Core.Tests;

public class PrefabHierarchyTests
{
    [Fact]
    public void LocalMatrixScalesThenRotatesThenTranslates()
    {
        var transform = new TransformInfo(new ObjectPointer(0, 1), Quaternion.Identity, new Vector3(1, 0, 0), new Vector3(2, 2, 2), [], new ObjectPointer(0, 0));

        var point = Vector3.Transform(new Vector3(1, 0, 0), PrefabHierarchy.LocalMatrix(transform));

        Assert.Equal(new Vector3(3, 0, 0), point);
    }

    [Fact]
    public void LocalMatrixRotatesAroundTheZAxisByANinetyDegreeTurn()
    {
        var turn = Quaternion.CreateFromAxisAngle(new Vector3(0, 0, 1), MathF.PI / 2);
        var transform = new TransformInfo(new ObjectPointer(0, 1), turn, Vector3.Zero, Vector3.One, [], new ObjectPointer(0, 0));

        var point = Vector3.Transform(new Vector3(1, 0, 0), PrefabHierarchy.LocalMatrix(transform));

        Assert.True(Vector3.Distance(new Vector3(0, 1, 0), point) < 1e-5f, $"got {point}");
    }
}
