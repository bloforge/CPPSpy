using System.Numerics;

namespace CppSpy.Core.Assets;

public static class GltfSceneBuilder
{
    public static GltfScene ForMesh(MeshReader.MeshData mesh)
    {
        string name = mesh.Name.Length == 0 ? "mesh" : mesh.Name;
        var primitive = new GltfScene.Primitive(mesh.Vertices, mesh.Normals, mesh.Uv, mesh.Triangles.ToArray(), null);
        return new GltfScene(
            [new GltfScene.Node(name, Vector3.Zero, Quaternion.Identity, Vector3.One, 0, [])],
            [0],
            [new GltfScene.Mesh(name, [primitive])],
            [],
            []);
    }
}
