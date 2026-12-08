namespace CppSpy.Core.Assets;

public sealed class RendererIndex
{
    private readonly Dictionary<string, List<RendererUse>> _usesByMesh;
    private readonly Dictionary<string, AssetRow> _rowsByKey;

    private RendererIndex(Dictionary<string, List<RendererUse>> usesByMesh, Dictionary<string, AssetRow> rowsByKey)
    {
        _usesByMesh = usesByMesh;
        _rowsByKey = rowsByKey;
    }

    public static RendererIndex Build(AssetCatalog catalog, CancellationToken token = default)
    {
        var rowsByKey = new Dictionary<string, AssetRow>(StringComparer.Ordinal);
        foreach (var row in catalog.Rows) rowsByKey.TryAdd(RowKey(row), row);
        var meshByGameObject = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in catalog.Rows)
        {
            token.ThrowIfCancellationRequested();
            if (row.TypeName != "MeshFilter") continue;
            var filter = RendererInfoReader.ReadMeshFilter(row.Serialized, row.Object);
            if (!filter.IsOk) continue;
            string? gameObject = PointerKey(row, filter.Value!.GameObject);
            string? mesh = PointerKey(row, filter.Value!.Mesh);
            if (gameObject is not null && mesh is not null) meshByGameObject.TryAdd(gameObject, mesh);
        }
        var uses = new Dictionary<string, List<RendererUse>>(StringComparer.Ordinal);
        foreach (var row in catalog.Rows)
        {
            token.ThrowIfCancellationRequested();
            if (row.TypeName is not ("MeshRenderer" or "SkinnedMeshRenderer")) continue;
            var info = RendererInfoReader.Read(row.Serialized, row.Object);
            if (!info.IsOk) continue;
            var value = info.Value!;
            string? gameObjectKey = PointerKey(row, value.GameObject);
            string? meshKey = value.Skinned ? PointerKey(row, value.Mesh!) : gameObjectKey is not null && meshByGameObject.TryGetValue(gameObjectKey, out var found) ? found : null;
            if (meshKey is null) continue;
            var use = new RendererUse(row, gameObjectKey is not null && rowsByKey.TryGetValue(gameObjectKey, out var gameObjectRow) ? gameObjectRow : null,
                value.Materials.Select(pointer => Lookup(rowsByKey, row, pointer)).ToList(), value.Skinned,
                value.Bones.Select(pointer => Lookup(rowsByKey, row, pointer)).ToList(), value.RootBone is { } root ? Lookup(rowsByKey, row, root) : null);
            if (!uses.TryGetValue(meshKey, out var list)) uses[meshKey] = list = [];
            list.Add(use);
        }
        return new RendererIndex(uses, rowsByKey);
    }

    public IReadOnlyList<RendererUse> UsesOf(AssetRow mesh) => _usesByMesh.TryGetValue(RowKey(mesh), out var list) ? list : [];

    public AssetRow? RowFor(AssetRow owner, ObjectPointer pointer) => Lookup(_rowsByKey, owner, pointer);

    public static string RowKey(AssetRow row) => $"{Path.GetFileName(row.File).ToLowerInvariant()}#{row.Object.PathId}";

    public static string? PointerKey(AssetRow owner, ObjectPointer pointer)
    {
        if (pointer.PathId == 0) return null;
        string file = pointer.FileId == 0 ? Path.GetFileName(owner.File) : ExternalName(owner.Serialized, pointer.FileId);
        return file.Length == 0 ? null : $"{file.ToLowerInvariant()}#{pointer.PathId}";
    }

    private static AssetRow? Lookup(Dictionary<string, AssetRow> rows, AssetRow owner, ObjectPointer pointer) =>
        PointerKey(owner, pointer) is { } key && rows.TryGetValue(key, out var row) ? row : null;

    private static string ExternalName(SerializedFile file, int fileId)
    {
        var externals = file.Externals;
        return fileId > 0 && fileId <= externals.Count ? Path.GetFileName(externals[fileId - 1]) : string.Empty;
    }
}
