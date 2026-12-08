using System.Numerics;

namespace CppSpy.Core.Assets;

public sealed record GltfScene(IReadOnlyList<GltfScene.Node> Nodes, IReadOnlyList<int> Roots, IReadOnlyList<GltfScene.Mesh> Meshes,
    IReadOnlyList<GltfScene.Material> Materials, IReadOnlyList<GltfScene.Image> Images, IReadOnlyList<GltfScene.Skin> Skins)
{
    public GltfScene(IReadOnlyList<GltfScene.Node> nodes, IReadOnlyList<int> roots, IReadOnlyList<GltfScene.Mesh> meshes,
        IReadOnlyList<GltfScene.Material> materials, IReadOnlyList<GltfScene.Image> images)
        : this(nodes, roots, meshes, materials, images, []) { }

    public sealed record Node(string Name, Vector3 Translation, Quaternion Rotation, Vector3 Scale, int? Mesh, IReadOnlyList<int> Children, int? Skin = null);

    public sealed record Mesh(string Name, IReadOnlyList<Primitive> Primitives);

    public sealed record Primitive(float[] Positions, float[]? Normals, float[]? Uvs, uint[] Indices, int? Material, ushort[]? Joints = null, float[]? Weights = null);

    public sealed record TextureRef(int Image, Vector2 Scale, Vector2 Offset);

    public sealed record Material(string Name, Vector4 BaseColor, TextureRef? BaseColorTexture, float Metallic, float Roughness,
        Vector3 Emissive, TextureRef? EmissiveTexture, TextureRef? NormalTexture, string AlphaMode, float AlphaCutoff, bool DoubleSided);

    public sealed record Image(string Name, byte[] Png);

    public sealed record Skin(IReadOnlyList<int> Joints, int? Skeleton, float[] InverseBindMatrices);
}
