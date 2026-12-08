using System.Numerics;

namespace CppSpy.Core.Assets;

public sealed record GltfScene(IReadOnlyList<GltfScene.Node> Nodes, IReadOnlyList<int> Roots, IReadOnlyList<GltfScene.Mesh> Meshes,
    IReadOnlyList<GltfScene.Material> Materials, IReadOnlyList<GltfScene.Image> Images)
{
    public sealed record Node(string Name, Vector3 Translation, Quaternion Rotation, Vector3 Scale, int? Mesh, IReadOnlyList<int> Children);

    public sealed record Mesh(string Name, IReadOnlyList<Primitive> Primitives);

    public sealed record Primitive(float[] Positions, float[]? Normals, float[]? Uvs, uint[] Indices, int? Material);

    public sealed record Material(string Name, Vector4 BaseColor, int? Image);

    public sealed record Image(string Name, byte[] Png);
}
