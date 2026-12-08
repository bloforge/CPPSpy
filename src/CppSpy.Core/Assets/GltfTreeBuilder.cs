using System.Numerics;

namespace CppSpy.Core.Assets;

public static class GltfTreeBuilder
{
    public sealed record Export(GltfScene Scene, int SkippedMeshes);

    private const int GameObjectClassId = 1;
    private const int TransformClassId = 4;
    private const int RectTransformClassId = 224;
    private const int MeshFilterClassId = 33;
    private const int MaxNodes = 20000;
    private const int MaxDepth = 256;
    private const int PointerSize = 12;

    public static Result<Export> Build(AssetCatalog catalog, AssetRow root, CancellationToken token = default)
    {
        if (root.Object.ClassId != GameObjectClassId) return Result<Export>.Fail("object is not a GameObject");
        var transform = TransformOf(root.Serialized, root.Object);
        if (!transform.IsOk) return Result<Export>.Fail(transform.Error!);
        var builder = new Builder(FileIndex(catalog), catalog.Streams, token);
        int? rootNode = builder.Transform(root.Serialized, transform.Value!, 0);
        if (builder.Overflowed) return Result<Export>.Fail($"game object tree has more than {MaxNodes:N0} objects");
        if (rootNode is not { } index) return Result<Export>.Fail("game object has no readable transform");
        var scene = new GltfScene(builder.Nodes, [index], builder.Meshes, [], []);
        return Result<Export>.Ok(new Export(scene, builder.SkippedMeshes));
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

    private sealed class Builder(Dictionary<string, SerializedFile> files, IReadOnlyDictionary<string, StreamSource> streams, CancellationToken token)
    {
        private readonly Dictionary<(SerializedFile, long), int?> _meshes = [];
        private readonly HashSet<(SerializedFile, long)> _visited = [];

        public List<GltfScene.Node> Nodes { get; } = [];

        public List<GltfScene.Mesh> Meshes { get; } = [];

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
            if (MeshOf(go.File, components.Value!) is not { } mesh) return (name, null);
            return (name, MeshIndex(mesh.File, mesh.Object));
        }

        private (SerializedFile File, SerializedObject Object)? MeshOf(SerializedFile file, IReadOnlyList<ObjectPointer> components)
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
                return data.Value!.Mesh is { } skinned ? Resolve(renderer.File, skinned, files) : FilterMesh(file, components);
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

        private int? MeshIndex(SerializedFile file, SerializedObject obj)
        {
            if (_meshes.TryGetValue((file, obj.PathId), out var cached)) return cached;
            int? result = null;
            var mesh = MeshReader.Read(file, obj, streams);
            if (mesh.IsOk)
            {
                var primitive = new GltfScene.Primitive(mesh.Value!.Vertices, mesh.Value.Normals, mesh.Value.Uv, mesh.Value.Triangles.ToArray(), null);
                Meshes.Add(new GltfScene.Mesh(mesh.Value.Name.Length == 0 ? "mesh" : mesh.Value.Name, [primitive]));
                result = Meshes.Count - 1;
            }
            else SkippedMeshes++;
            _meshes[(file, obj.PathId)] = result;
            return result;
        }
    }
}
