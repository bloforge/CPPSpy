using System.Windows.Media;
using System.Windows.Media.Media3D;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public static class MeshModel
{
    public const int MaxTriangles = 1_000_000;
    public const int MaxOverlayBars = 50_000;

    private const double BarWidthRatio = 0.0015;
    private const double NormalLengthRatio = 0.04;

    private static readonly Color[] Palette =
    [
        Color.FromRgb(150, 185, 220),
        Color.FromRgb(225, 165, 120),
        Color.FromRgb(150, 210, 150),
        Color.FromRgb(210, 170, 220),
        Color.FromRgb(220, 210, 130),
        Color.FromRgb(140, 200, 200),
        Color.FromRgb(230, 150, 160),
        Color.FromRgb(180, 180, 180),
    ];

    public static Result<MeshScene> Build(MeshReader.MeshData mesh)
    {
        int vertexCount = mesh.VertexCount;
        if (mesh.Triangles.Any(index => index >= vertexCount)) return Result<MeshScene>.Fail($"mesh {mesh.Name} has triangle indices past its vertices");
        var points = Points(mesh.Vertices);
        var normals = mesh.Normals is null ? null : Normals(mesh.Normals);
        var (center, radius) = Bounds(points);
        var ranges = mesh.SubMeshes ?? new[] { new MeshReader.SubMeshRange(0, 0, mesh.Triangles.Count) };
        var solid = Solid(mesh.Triangles, ranges, points, normals);
        var wire = EdgeCount(mesh.Triangles) <= MaxOverlayBars ? Wire(mesh.Triangles, points, radius * BarWidthRatio) : null;
        var bars = mesh.VertexCount <= MaxOverlayBars && normals is not null ? NormalBars(points, normals, radius) : null;
        return Result<MeshScene>.Ok(new MeshScene(solid, wire, bars, Lights(), center, radius, vertexCount, mesh.Triangles.Count / 3, ranges.Count, mesh.SkippedSubMeshes));
    }

    private static Point3DCollection Points(float[] values)
    {
        var points = new Point3DCollection(values.Length / 3);
        for (int i = 0; i + 2 < values.Length; i += 3) points.Add(new Point3D(-values[i], values[i + 1], values[i + 2]));
        points.Freeze();
        return points;
    }

    private static Vector3DCollection Normals(float[] values)
    {
        var normals = new Vector3DCollection(values.Length / 3);
        for (int i = 0; i + 2 < values.Length; i += 3) normals.Add(new Vector3D(-values[i], values[i + 1], values[i + 2]));
        normals.Freeze();
        return normals;
    }

    private static (Point3D Center, double Radius) Bounds(Point3DCollection points)
    {
        if (points.Count == 0) return (new Point3D(0, 0, 0), 1);
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach (var point in points)
        {
            minX = Math.Min(minX, point.X);
            minY = Math.Min(minY, point.Y);
            minZ = Math.Min(minZ, point.Z);
            maxX = Math.Max(maxX, point.X);
            maxY = Math.Max(maxY, point.Y);
            maxZ = Math.Max(maxZ, point.Z);
        }
        var center = new Point3D((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2);
        double radius = Math.Sqrt(Math.Pow(maxX - minX, 2) + Math.Pow(maxY - minY, 2) + Math.Pow(maxZ - minZ, 2)) / 2;
        return (center, radius > 0 ? radius : 1);
    }

    private static Model3DGroup Solid(IReadOnlyList<uint> triangles, IReadOnlyList<MeshReader.SubMeshRange> ranges, Point3DCollection points, Vector3DCollection? normals)
    {
        var group = new Model3DGroup();
        for (int i = 0; i < ranges.Count; i++)
        {
            var range = ranges[i];
            var indices = new Int32Collection(range.IndexCount);
            for (int k = range.FirstIndex; k < range.FirstIndex + range.IndexCount; k++) indices.Add((int)triangles[k]);
            indices.Freeze();
            var geometry = new MeshGeometry3D { Positions = points, Normals = normals, TriangleIndices = indices };
            geometry.Freeze();
            var material = new DiffuseMaterial(new SolidColorBrush(Palette[range.SubMesh % Palette.Length]));
            material.Freeze();
            group.Children.Add(new GeometryModel3D(geometry, material) { BackMaterial = material });
        }
        group.Freeze();
        return group;
    }

    private static int EdgeCount(IReadOnlyList<uint> triangles)
    {
        var edges = new HashSet<ulong>();
        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            AddEdge(edges, triangles[t], triangles[t + 1]);
            AddEdge(edges, triangles[t + 1], triangles[t + 2]);
            AddEdge(edges, triangles[t + 2], triangles[t]);
        }
        return edges.Count;
    }

    private static void AddEdge(HashSet<ulong> edges, uint a, uint b) => edges.Add(a < b ? ((ulong)a << 32) | b : ((ulong)b << 32) | a);

    private static Model3DGroup? Wire(IReadOnlyList<uint> triangles, Point3DCollection points, double width)
    {
        var positions = new Point3DCollection();
        var indices = new Int32Collection();
        var seen = new HashSet<ulong>();
        for (int t = 0; t + 2 < triangles.Count; t += 3)
        {
            for (int e = 0; e < 3; e++)
            {
                uint a = triangles[t + e];
                uint b = triangles[t + (e + 1) % 3];
                ulong key = a < b ? ((ulong)a << 32) | b : ((ulong)b << 32) | a;
                if (!seen.Add(key)) continue;
                AddBar(positions, indices, points[(int)a], points[(int)b], width);
            }
        }
        return Overlay(positions, indices, new SolidColorBrush(Color.FromRgb(90, 210, 255)));
    }

    private static Model3DGroup NormalBars(Point3DCollection points, Vector3DCollection normals, double radius)
    {
        var positions = new Point3DCollection();
        var indices = new Int32Collection();
        double length = radius * NormalLengthRatio;
        for (int v = 0; v < points.Count && v < normals.Count; v++)
        {
            var from = points[v];
            var to = from + normals[v] * length;
            AddBar(positions, indices, from, to, radius * BarWidthRatio);
        }
        return Overlay(positions, indices, new SolidColorBrush(Color.FromRgb(255, 220, 90)));
    }

    private static Model3DGroup Overlay(Point3DCollection positions, Int32Collection indices, SolidColorBrush brush)
    {
        positions.Freeze();
        indices.Freeze();
        var geometry = new MeshGeometry3D { Positions = positions, TriangleIndices = indices };
        geometry.Freeze();
        var material = new EmissiveMaterial(brush);
        material.Freeze();
        var group = new Model3DGroup();
        group.Children.Add(new GeometryModel3D(geometry, material) { BackMaterial = material });
        group.Freeze();
        return group;
    }

    private static void AddBar(Point3DCollection positions, Int32Collection indices, Point3D from, Point3D to, double width)
    {
        var offset = to - from;
        double length = offset.Length;
        if (length == 0) return;
        var direction = offset / length;
        var axis = Math.Abs(direction.X) < 0.9 ? new Vector3D(1, 0, 0) : new Vector3D(0, 1, 0);
        var side = Vector3D.CrossProduct(direction, axis);
        side.Normalize();
        side *= width;
        var up = Vector3D.CrossProduct(direction, side);
        Vector3D[] corners = [side + up, -side + up, -side - up, side - up];
        int start = positions.Count;
        foreach (var corner in corners) positions.Add(from + corner);
        foreach (var corner in corners) positions.Add(to + corner);
        for (int k = 0; k < 4; k++)
        {
            int next = (k + 1) % 4;
            indices.Add(start + k);
            indices.Add(start + next);
            indices.Add(start + 4 + next);
            indices.Add(start + k);
            indices.Add(start + 4 + next);
            indices.Add(start + 4 + k);
        }
    }

    private static Model3DGroup Lights()
    {
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(90, 90, 90)));
        group.Children.Add(new DirectionalLight(Colors.White, new Vector3D(-1, -1, -2)));
        group.Freeze();
        return group;
    }
}
