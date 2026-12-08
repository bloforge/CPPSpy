using System.Numerics;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public static class MeshSkeleton
{
    private const double WidthRatio = 0.004;

    public static Model3DGroup? Build(MeshReader.MeshData mesh, RendererUse use, RendererIndex index)
    {
        if (!use.Skinned || mesh.BindPoses is null) return null;
        int count = Math.Min(use.Bones.Count, mesh.BindPoses.Length / 16);
        if (count == 0) return null;
        var points = new Point3D[count];
        var byKey = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            points[i] = BonePosition(mesh.BindPoses, i);
            if (use.Bones[i] is { } bone) byKey.TryAdd(RendererIndex.RowKey(bone), i);
        }
        double size = Extent(points);
        var positions = new Point3DCollection();
        var indices = new Int32Collection();
        for (int i = 0; i < count; i++)
        {
            if (ParentOf(use.Bones[i], index, byKey) is not { } parent || parent == i) continue;
            MeshModel.AddBar(positions, indices, points[parent], points[i], size * WidthRatio);
        }
        if (indices.Count == 0) return null;
        return MeshModel.Overlay(positions, indices, new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(255, 140, 60)));
    }

    private static int? ParentOf(AssetRow? bone, RendererIndex index, Dictionary<string, int> byKey)
    {
        if (bone is null) return null;
        var bytes = bone.Serialized.ObjectBytes(bone.Object);
        if (!bytes.IsOk) return null;
        var transform = TransformInfo.Read(bytes.Value!, bone.Serialized.BigEndian);
        if (!transform.IsOk || transform.Value!.Father.PathId == 0) return null;
        var father = index.RowFor(bone, transform.Value.Father);
        return father is not null && byKey.TryGetValue(RendererIndex.RowKey(father), out int parent) ? parent : null;
    }

    private static Point3D BonePosition(float[] poses, int bone)
    {
        var values = new float[16];
        Array.Copy(poses, bone * 16, values, 0, 16);
        var matrix = new Matrix4x4(values[0], values[1], values[2], values[3], values[4], values[5], values[6], values[7],
            values[8], values[9], values[10], values[11], values[12], values[13], values[14], values[15]);
        if (!Matrix4x4.Invert(Matrix4x4.Transpose(matrix), out var world)) return new Point3D(0, 0, 0);
        var translation = world.Translation;
        return new Point3D(-translation.X, translation.Y, translation.Z);
    }

    private static double Extent(Point3D[] points)
    {
        if (points.Length == 0) return 1;
        double minX = points.Min(p => p.X), maxX = points.Max(p => p.X);
        double minY = points.Min(p => p.Y), maxY = points.Max(p => p.Y);
        double minZ = points.Min(p => p.Z), maxZ = points.Max(p => p.Z);
        double size = Math.Sqrt(Math.Pow(maxX - minX, 2) + Math.Pow(maxY - minY, 2) + Math.Pow(maxZ - minZ, 2));
        return size > 0 ? size : 1;
    }
}
