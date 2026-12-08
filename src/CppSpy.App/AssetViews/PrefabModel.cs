using System.Numerics;
using System.Windows.Media.Media3D;
using CppSpy.Core;
using CppSpy.Core.Assets;

namespace CppSpy.App.AssetViews;

public static class PrefabModel
{
    public static Result<MeshScene> Build(IReadOnlyList<PrefabPart> parts, AssetCatalog catalog, RendererIndex index)
    {
        var root = new Model3DGroup();
        int drawn = 0, failed = 0, triangles = 0, vertices = 0, subMeshes = 0;
        bool cut = false;
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        foreach (var part in parts)
        {
            var read = MeshReader.Read(part.Mesh.Serialized, part.Mesh.Object, catalog.Streams);
            if (!read.IsOk)
            {
                failed++;
                continue;
            }
            var mesh = read.Value!;
            int count = mesh.Triangles.Count / 3;
            if (triangles + count > MeshModel.MaxTriangles)
            {
                cut = true;
                break;
            }
            var materials = part.Use is null ? Array.Empty<SubMaterial?>() : MeshTextured.Materials(part.Use, catalog, index);
            var group = MeshModel.Textured(mesh, materials, part.World);
            foreach (var child in group.Children) root.Children.Add(child);
            for (int v = 0; v + 2 < mesh.Vertices.Length; v += 3)
            {
                var p = Vector3.Transform(new Vector3(mesh.Vertices[v], mesh.Vertices[v + 1], mesh.Vertices[v + 2]), part.World);
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            drawn++;
            triangles += count;
            vertices += mesh.VertexCount;
            subMeshes += mesh.SubMeshes?.Count ?? 1;
        }
        if (drawn == 0) return Result<MeshScene>.Fail("no mesh under this object could be read");
        root.Freeze();
        var center = new Point3D((min.X + max.X) / 2, (min.Y + max.Y) / 2, (min.Z + max.Z) / 2);
        double radius = Vector3.Distance(min, max) / 2;
        var notes = new List<string>();
        if (cut) notes.Add($"showing {drawn} of {parts.Count} meshes, the limit is {MeshModel.MaxTriangles} triangles");
        if (failed > 0) notes.Add($"{failed} meshes could not be read");
        return Result<MeshScene>.Ok(new MeshScene(root, null, null, null, MeshModel.Lights(), center, radius > 0 ? radius : 1, vertices, triangles, subMeshes, 0, notes.Count == 0 ? null : string.Join("; ", notes)));
    }
}
