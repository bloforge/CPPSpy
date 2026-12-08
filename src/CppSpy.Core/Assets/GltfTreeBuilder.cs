using System.Numerics;

namespace CppSpy.Core.Assets;

public static class GltfTreeBuilder
{
    public sealed record Export(GltfScene Scene, int SkippedMeshes, int Materials, int Images);

    private const int GameObjectClassId = 1;
    private const int TransformClassId = 4;
    private const int RectTransformClassId = 224;
    private const int MeshFilterClassId = 33;
    private const int MaterialClassId = 21;
    private const int MaxNodes = 20000;
    private const int MaxDepth = 256;
    private const int PointerSize = 12;
    public const int DefaultTextureSide = 2048;

    public static Result<Export> Build(AssetCatalog catalog, AssetRow root, int maxTextureSide = DefaultTextureSide, CancellationToken token = default) =>
        Build(catalog, [root], maxTextureSide, token);

    public static Result<Export> Build(AssetCatalog catalog, IReadOnlyList<AssetRow> roots, int maxTextureSide = DefaultTextureSide, CancellationToken token = default)
    {
        if (roots.Count == 0) return Result<Export>.Fail("no objects selected");
        var builder = new Builder(FileIndex(catalog), catalog.Streams, new GltfImages(catalog.Streams, maxTextureSide), token);
        var rootNodes = new List<int>();
        foreach (var root in roots)
        {
            if (root.Object.ClassId != GameObjectClassId) return Result<Export>.Fail("object is not a GameObject");
            var transform = TransformOf(root.Serialized, root.Object);
            if (!transform.IsOk) return Result<Export>.Fail(transform.Error!);
            if (builder.Transform(root.Serialized, transform.Value!, 0) is { } index) rootNodes.Add(index);
            if (builder.Overflowed) return Result<Export>.Fail($"game object tree has more than {MaxNodes:N0} objects");
        }
        if (rootNodes.Count == 0) return Result<Export>.Fail("game object has no readable transform");
        var scene = new GltfScene(builder.Nodes, rootNodes, builder.Meshes, builder.Materials, builder.Images.Items);
        return Result<Export>.Ok(new Export(scene, builder.SkippedMeshes, builder.Materials.Count, builder.Images.Items.Count));
    }

    private static bool IsTransform(SerializedObject obj) => obj.ClassId is TransformClassId or RectTransformClassId;

    private static Result<SerializedObject> TransformOf(SerializedFile file, SerializedObject gameObject)
    {
        var components = ComponentPointers(file, gameObject);
        if (!components.IsOk) return Result<SerializedObject>.Fail(components.Error!);
        foreach (var pointer in components.Value!)
        {
            if (!file.ObjectsByPathId.TryGetValue(pointer.PathId, out var target) || pointer.FileId != 0) continue;
            if (IsTransform(target)) return Result<SerializedObject>.Ok(target);
        }
        return Result<SerializedObject>.Fail("game object has no transform");
    }

    private static Result<IReadOnlyList<ObjectPointer>> ComponentPointers(SerializedFile file, SerializedObject gameObject)
    {
        var bytes = file.ObjectBytes(gameObject);
        if (!bytes.IsOk) return Result<IReadOnlyList<ObjectPointer>>.Fail(bytes.Error!);
        try
        {
            var cursor = new ByteCursor(bytes.Value!, 0, bytes.Value!.Length, file.BigEndian);
            int count = cursor.ReadInt32();
            if (count < 0 || (long)count * PointerSize > cursor.Remaining) return Result<IReadOnlyList<ObjectPointer>>.Fail("component count is out of range");
            var result = new List<ObjectPointer>(count);
            for (int i = 0; i < count; i++) result.Add(RendererReader.ReadPointer(cursor));
            return Result<IReadOnlyList<ObjectPointer>>.Ok(result);
        }
        catch (AssetFormatException exception)
        {
            return Result<IReadOnlyList<ObjectPointer>>.Fail(exception.Message);
        }
    }

    private static Dictionary<string, SerializedFile> FileIndex(AssetCatalog catalog)
    {
        var files = new Dictionary<string, SerializedFile>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in catalog.Rows) files.TryAdd(Path.GetFileName(row.File), row.Serialized);
        return files;
    }

    private static (SerializedFile File, SerializedObject Object)? Resolve(SerializedFile from, ObjectPointer pointer, Dictionary<string, SerializedFile> files)
    {
        if (pointer.PathId == 0) return null;
        if (pointer.FileId == 0)
            return from.ObjectsByPathId.TryGetValue(pointer.PathId, out var local) ? (from, local) : null;
        if (pointer.FileId < 0 || pointer.FileId > from.Externals.Count) return null;
        if (!files.TryGetValue(Path.GetFileName(from.Externals[pointer.FileId - 1]), out var external)) return null;
        return external.ObjectsByPathId.TryGetValue(pointer.PathId, out var target) ? (external, target) : null;
    }

    private sealed record Piece(uint[] Indices, int SubMesh);

    private sealed record Geometry(string Name, float[] Positions, float[]? Normals, float[]? Uvs, IReadOnlyList<Piece> Pieces);

    private sealed record Target(SerializedFile MeshFile, SerializedObject Mesh, SerializedFile RendererFile, IReadOnlyList<ObjectPointer> Materials);

    private sealed class Builder(Dictionary<string, SerializedFile> files, IReadOnlyDictionary<string, StreamSource> streams, GltfImages images, CancellationToken token)
    {
        private readonly Dictionary<(SerializedFile, long), Geometry?> _geometry = [];
        private readonly Dictionary<(SerializedFile, long), int?> _materials = [];
        private readonly HashSet<(SerializedFile, long)> _visited = [];

        public List<GltfScene.Node> Nodes { get; } = [];

        public List<GltfScene.Mesh> Meshes { get; } = [];

        public List<GltfScene.Material> Materials { get; } = [];

        public GltfImages Images => images;

        public bool Overflowed { get; private set; }

        public int SkippedMeshes { get; private set; }

        public int? Transform(SerializedFile file, SerializedObject transformObject, int depth)
        {
            token.ThrowIfCancellationRequested();
            if (depth > MaxDepth || !_visited.Add((file, transformObject.PathId))) return null;
            if (Nodes.Count >= MaxNodes)
            {
                Overflowed = true;
                return null;
            }
            var bytes = file.ObjectBytes(transformObject);
            if (!bytes.IsOk) return null;
            var info = TransformInfo.Read(bytes.Value!, file.BigEndian);
            if (!info.IsOk) return null;
            var value = info.Value!;
            int index = Nodes.Count;
            Nodes.Add(new GltfScene.Node("", Vector3.Zero, Quaternion.Identity, Vector3.One, null, []));
            var (name, mesh) = GameObjectParts(file, value.GameObject);
            var children = new List<int>();
            foreach (var child in value.Children)
            {
                if (!child.IsLocal || Overflowed) continue;
                if (file.ObjectsByPathId.TryGetValue(child.PathId, out var childObject) && IsTransform(childObject)
                    && Transform(file, childObject, depth + 1) is { } childIndex)
                    children.Add(childIndex);
            }
            Nodes[index] = new GltfScene.Node(name, value.LocalPosition, value.LocalRotation, value.LocalScale, mesh, children);
            return index;
        }

        private (string Name, int? Mesh) GameObjectParts(SerializedFile file, ObjectPointer pointer)
        {
            if (Resolve(file, pointer, files) is not { } go || go.Object.ClassId != GameObjectClassId) return ("missing game object", null);
            string name = go.File.ObjectName(go.Object);
            var components = ComponentPointers(go.File, go.Object);
            if (!components.IsOk) return (name, null);
            if (RendererTarget(go.File, components.Value!) is not { } target) return (name, null);
            return (name, MeshIndex(target));
        }

        private Target? RendererTarget(SerializedFile file, IReadOnlyList<ObjectPointer> components)
        {
            foreach (var component in components)
            {
                if (Resolve(file, component, files) is not { } renderer) continue;
                if (renderer.Object.ClassId is not (RendererReader.MeshRendererClassId or RendererReader.SkinnedMeshRendererClassId)) continue;
                var data = RendererReader.Read(renderer.File, renderer.Object);
                if (!data.IsOk)
                {
                    SkippedMeshes++;
                    return null;
                }
                var mesh = data.Value!.Mesh is { } skinned ? Resolve(renderer.File, skinned, files) : FilterMesh(file, components);
                return mesh is { } found ? new Target(found.File, found.Object, renderer.File, data.Value.Materials) : null;
            }
            return null;
        }

        private (SerializedFile File, SerializedObject Object)? FilterMesh(SerializedFile file, IReadOnlyList<ObjectPointer> components)
        {
            foreach (var component in components)
            {
                if (Resolve(file, component, files) is not { } found || found.Object.ClassId != MeshFilterClassId) continue;
                var bytes = found.File.ObjectBytes(found.Object);
                if (!bytes.IsOk || bytes.Value!.Length < PointerSize * 2) return null;
                var cursor = new ByteCursor(bytes.Value!, PointerSize, bytes.Value!.Length, found.File.BigEndian);
                return Resolve(found.File, RendererReader.ReadPointer(cursor), files);
            }
            return null;
        }

        private int? MeshIndex(Target target)
        {
            var geometry = GeometryOf(target.MeshFile, target.Mesh);
            if (geometry is null)
            {
                SkippedMeshes++;
                return null;
            }
            var materials = target.Materials.Select(pointer => MaterialIndex(target.RendererFile, pointer)).ToList();
            var primitives = geometry.Pieces.Select(piece =>
                new GltfScene.Primitive(geometry.Positions, geometry.Normals, geometry.Uvs, piece.Indices,
                    piece.SubMesh < materials.Count ? materials[piece.SubMesh] : null)).ToList();
            Meshes.Add(new GltfScene.Mesh(geometry.Name, primitives));
            return Meshes.Count - 1;
        }

        private Geometry? GeometryOf(SerializedFile file, SerializedObject obj)
        {
            if (_geometry.TryGetValue((file, obj.PathId), out var cached)) return cached;
            Geometry? result = null;
            var mesh = MeshReader.Read(file, obj, streams);
            if (mesh.IsOk)
            {
                var data = mesh.Value!;
                var triangles = data.Triangles.ToArray();
                var pieces = data.SubMeshes is { Count: > 0 } ranges
                    ? ranges.Where(range => range.IndexCount >= 3 && range.FirstIndex >= 0 && range.FirstIndex + range.IndexCount <= triangles.Length)
                        .Select(range => new Piece(triangles.AsSpan(range.FirstIndex, range.IndexCount).ToArray(), range.SubMesh)).ToList()
                    : [new Piece(triangles, 0)];
                if (pieces.Count > 0)
                    result = new Geometry(data.Name.Length == 0 ? "mesh" : data.Name, data.Vertices, data.Normals, data.Uv, pieces);
            }
            _geometry[(file, obj.PathId)] = result;
            return result;
        }

        private int? MaterialIndex(SerializedFile file, ObjectPointer pointer)
        {
            if (Resolve(file, pointer, files) is not { } found || found.Object.ClassId != MaterialClassId) return null;
            if (_materials.TryGetValue((found.File, found.Object.PathId), out var known)) return known;
            int? result = null;
            var info = MaterialReader.Read(found.File, found.Object);
            if (info.IsOk)
            {
                var name = info.Value!.Name.Length == 0 ? found.File.ObjectName(found.Object) : info.Value.Name;
                Materials.Add(GltfMaterials.Build(name, info.Value, texture => TextureIndex(found.File, texture)));
                result = Materials.Count - 1;
            }
            _materials[(found.File, found.Object.PathId)] = result;
            return result;
        }

        private int? TextureIndex(SerializedFile file, ObjectPointer pointer) =>
            Resolve(file, pointer, files) is { } texture ? images.Add(texture.File, texture.Object) : null;
    }
}
