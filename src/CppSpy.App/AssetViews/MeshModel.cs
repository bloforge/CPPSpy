using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public static class MeshModel
{
    public const int MaxTriangles = 1_000_000;
    public const int MaxOverlayBars = 50_000;
    private const int PaintWidth = 2048;
    private const int GridLinesPerSide = 40;
    private const int MaxPaintHeight = 4096;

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
        var points = Points(mesh.Vertices, System.Numerics.Matrix4x4.Identity);
        var normals = mesh.Normals is null ? null : Normals(mesh.Normals, System.Numerics.Matrix4x4.Identity);
        var (center, radius) = Bounds(points);
        var ranges = mesh.SubMeshes ?? new[] { new MeshReader.SubMeshRange(0, 0, mesh.Triangles.Count) };
        var solid = Solid(mesh.Triangles, ranges, points, normals, null, subMesh => Diffuse(new SolidColorBrush(Palette[subMesh % Palette.Length])));
        var painted = mesh.Colors is null ? null : Painted(mesh, ranges, points, normals);
        var wire = EdgeCount(mesh.Triangles) <= MaxOverlayBars ? Wire(mesh.Triangles, points, radius * BarWidthRatio) : null;
        var bars = mesh.VertexCount <= MaxOverlayBars && normals is not null ? NormalBars(points, normals, radius) : null;
        return Result<MeshScene>.Ok(new MeshScene(solid, painted, wire, bars, Lights(), center, radius, vertexCount, mesh.Triangles.Count / 3, ranges.Count, mesh.SkippedSubMeshes));
    }

    private static Model3DGroup? Painted(MeshReader.MeshData mesh, IReadOnlyList<MeshReader.SubMeshRange> ranges, Point3DCollection points, Vector3DCollection? normals)
    {
        int count = mesh.VertexCount;
        int width = Math.Min(count, PaintWidth);
        int height = (count + width - 1) / width;
        if (height > MaxPaintHeight) return null;
        var pixels = new byte[width * height * 4];
        var texCoords = new PointCollection(count);
        var colours = mesh.Colors!;
        for (int v = 0; v < count; v++)
        {
            int x = v % width;
            int y = v / width;
            int at = (y * width + x) * 4;
            pixels[at] = ToByte(colours[v * 4 + 2]);
            pixels[at + 1] = ToByte(colours[v * 4 + 1]);
            pixels[at + 2] = ToByte(colours[v * 4]);
            pixels[at + 3] = 255;
            texCoords.Add(new Point((x + 0.5) / width, (y + 0.5) / height));
        }
        texCoords.Freeze();
        var bitmap = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
        bitmap.Freeze();
        return Solid(mesh.Triangles, ranges, points, normals, texCoords, _ => Diffuse(new ImageBrush(bitmap)));
    }

    private static byte ToByte(float value) => (byte)Math.Clamp(Math.Round(value * 255), 0, 255);

    public static Model3DGroup Textured(MeshReader.MeshData mesh, IReadOnlyList<SubMaterial?> materials, System.Numerics.Matrix4x4 world)
    {
        var points = Points(mesh.Vertices, world);
        var normals = mesh.Normals is null ? null : Normals(mesh.Normals, world);
        var ranges = mesh.SubMeshes ?? new[] { new MeshReader.SubMeshRange(0, 0, mesh.Triangles.Count) };
        var group = new Model3DGroup();
        foreach (var range in ranges)
        {
            var single = new[] { range };
            var sub = range.SubMesh < materials.Count ? materials[range.SubMesh] : null;
            var solid = sub is null
                ? Solid(mesh.Triangles, single, points, normals, null, _ => Diffuse(new SolidColorBrush(Palette[range.SubMesh % Palette.Length])))
                : Solid(mesh.Triangles, single, points, normals, TexCoords(mesh.Uv, mesh.VertexCount, sub), _ => Diffuse(new ImageBrush(sub.Image)));
            foreach (var child in solid.Children) group.Children.Add(child);
        }
        group.Freeze();
        return group;
    }

    private static PointCollection TexCoords(float[]? uv, int count, SubMaterial sub)
    {
        var coords = new PointCollection(count);
        for (int v = 0; v < count; v++)
        {
            double u = uv is null ? 0 : uv[v * 2];
            double w = uv is null ? 0 : uv[v * 2 + 1];
            coords.Add(new Point(u * sub.ScaleX + sub.OffsetX, 1 - (w * sub.ScaleY + sub.OffsetY)));
        }
        coords.Freeze();
        return coords;
    }

    private static Material Diffuse(Brush brush)
    {
        brush.Freeze();
        var material = new DiffuseMaterial(brush);
        material.Freeze();
        return material;
    }

    private static Point3DCollection Points(float[] values, System.Numerics.Matrix4x4 world)
    {
        var points = new Point3DCollection(values.Length / 3);
        for (int i = 0; i + 2 < values.Length; i += 3)
        {
            var p = System.Numerics.Vector3.Transform(new System.Numerics.Vector3(values[i], values[i + 1], values[i + 2]), world);
            points.Add(new Point3D(-p.X, p.Y, p.Z));
        }
        points.Freeze();
        return points;
    }

    private static Vector3DCollection Normals(float[] values, System.Numerics.Matrix4x4 world)
    {
        System.Numerics.Matrix4x4.Invert(world, out var inverse);
        var normalMatrix = System.Numerics.Matrix4x4.Transpose(inverse);
        var normals = new Vector3DCollection(values.Length / 3);
        for (int i = 0; i + 2 < values.Length; i += 3)
        {
            var n = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.TransformNormal(new System.Numerics.Vector3(values[i], values[i + 1], values[i + 2]), normalMatrix));
            normals.Add(new Vector3D(-n.X, n.Y, n.Z));
        }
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

    private static Model3DGroup Solid(IReadOnlyList<uint> triangles, IReadOnlyList<MeshReader.SubMeshRange> ranges, Point3DCollection points, Vector3DCollection? normals,
        PointCollection? texCoords, Func<int, Material> materialFor)
    {
        var group = new Model3DGroup();
        for (int i = 0; i < ranges.Count; i++)
        {
            var range = ranges[i];
            var indices = new Int32Collection(range.IndexCount);
            for (int k = range.FirstIndex; k < range.FirstIndex + range.IndexCount; k++) indices.Add((int)triangles[k]);
            indices.Freeze();
            var geometry = new MeshGeometry3D { Positions = points, Normals = normals, TextureCoordinates = texCoords, TriangleIndices = indices };
            geometry.Freeze();
            var material = materialFor(range.SubMesh);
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

    internal static Model3DGroup Overlay(Point3DCollection positions, Int32Collection indices, SolidColorBrush brush)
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

    internal static void AddBar(Point3DCollection positions, Int32Collection indices, Point3D from, Point3D to, double width)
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

    internal static Model3DGroup FlatLights()
    {
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(235, 235, 235)));
        group.Freeze();
        return group;
    }

    public static Model3DGroup Unlit(Model3DGroup source)
    {
        var group = new Model3DGroup();
        foreach (var child in source.Children)
        {
            if (child is GeometryModel3D { Material: DiffuseMaterial diffuse } geometry)
            {
                var material = new EmissiveMaterial(diffuse.Brush);
                material.Freeze();
                group.Children.Add(new GeometryModel3D(geometry.Geometry, material) { BackMaterial = material });
            }
            else
            {
                group.Children.Add(child);
            }
        }
        group.Freeze();
        return group;
    }

    public static Model3DGroup Grid(Rect3D bounds)
    {
        double size = Math.Max(Math.Max(bounds.SizeX, bounds.SizeZ), 1e-6);
        double step = Math.Pow(10, Math.Floor(Math.Log10(size)));
        while (size * 1.5 / step > GridLinesPerSide) step *= 2;
        double extent = Math.Ceiling(size * 1.5 / step) * step;
        double centerX = bounds.X + bounds.SizeX / 2;
        double centerZ = bounds.Z + bounds.SizeZ / 2;
        double y = bounds.Y;
        double width = size * BarWidthRatio;
        var positions = new Point3DCollection();
        var indices = new Int32Collection();
        for (double offset = -extent; offset <= extent + step / 2; offset += step)
        {
            AddBar(positions, indices, new Point3D(centerX + offset, y, centerZ - extent), new Point3D(centerX + offset, y, centerZ + extent), width);
            AddBar(positions, indices, new Point3D(centerX - extent, y, centerZ + offset), new Point3D(centerX + extent, y, centerZ + offset), width);
        }
        return Overlay(positions, indices, new SolidColorBrush(Color.FromRgb(120, 120, 120)));
    }

    internal static Model3DGroup Lights()
    {
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(90, 90, 90)));
        group.Children.Add(new DirectionalLight(Colors.White, new Vector3D(-1, -1, -2)));
        group.Freeze();
        return group;
    }
}
