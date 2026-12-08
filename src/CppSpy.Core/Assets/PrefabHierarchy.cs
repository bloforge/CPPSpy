using System.Numerics;

namespace CppSpy.Core.Assets;

public sealed record PrefabPart(AssetRow Mesh, Matrix4x4 World, RendererUse? Use);

public static class PrefabHierarchy
{
    private const int MaxNodes = 20_000;
    private const int PointerSize = 12;

    public static IReadOnlyList<PrefabPart> Collect(RendererIndex index, AssetRow gameObject)
    {
        var parts = new List<PrefabPart>();
        var root = Components(gameObject, index).FirstOrDefault(row => row.TypeName == "Transform");
        if (root is null) return parts;
        var pending = new Stack<(AssetRow Transform, Matrix4x4 Parent)>();
        pending.Push((root, Matrix4x4.Identity));
        var visited = new HashSet<string>(StringComparer.Ordinal);
        while (pending.Count > 0 && visited.Count < MaxNodes)
        {
            var (row, parent) = pending.Pop();
            if (!visited.Add(RendererIndex.RowKey(row))) continue;
            var bytes = row.Serialized.ObjectBytes(row.Object);
            if (!bytes.IsOk) continue;
            var info = TransformInfo.Read(bytes.Value!, row.Serialized.BigEndian);
            if (!info.IsOk) continue;
            var transform = info.Value!;
            var world = LocalMatrix(transform) * parent;
            if (index.RowFor(row, transform.GameObject) is { } owner) AddParts(owner, world, index, parts);
            foreach (var child in transform.Children)
            {
                if (index.RowFor(row, child) is { } childRow) pending.Push((childRow, world));
            }
        }
        return parts;
    }

    internal static Matrix4x4 LocalMatrix(TransformInfo transform) =>
        Matrix4x4.CreateScale(transform.LocalScale) * Matrix4x4.CreateFromQuaternion(transform.LocalRotation) * Matrix4x4.CreateTranslation(transform.LocalPosition);

    private static void AddParts(AssetRow owner, Matrix4x4 world, RendererIndex index, List<PrefabPart> parts)
    {
        foreach (var component in Components(owner, index))
        {
            if (MeshOf(component, index) is not { } mesh) continue;
            var use = index.UsesOf(mesh).FirstOrDefault(candidate => candidate.GameObject is { } go && RendererIndex.RowKey(go) == RendererIndex.RowKey(owner));
            parts.Add(new PrefabPart(mesh, world, use));
        }
    }

    private static AssetRow? MeshOf(AssetRow component, RendererIndex index)
    {
        ObjectPointer? pointer = null;
        if (component.TypeName == "MeshFilter")
        {
            var filter = RendererInfoReader.ReadMeshFilter(component.Serialized, component.Object);
            if (filter.IsOk) pointer = filter.Value!.Mesh;
        }
        else if (component.TypeName == "SkinnedMeshRenderer")
        {
            var renderer = RendererInfoReader.Read(component.Serialized, component.Object);
            if (renderer.IsOk) pointer = renderer.Value!.Mesh;
        }
        return pointer is { } target && index.RowFor(component, target) is { TypeName: "Mesh" } mesh ? mesh : null;
    }

    private static List<AssetRow> Components(AssetRow owner, RendererIndex index)
    {
        var rows = new List<AssetRow>();
        var bytes = owner.Serialized.ObjectBytes(owner.Object);
        if (!bytes.IsOk) return rows;
        var data = bytes.Value!;
        if (data.Length < 4) return rows;
        int count = BitConverter.ToInt32(data, 0);
        if (count < 0 || 4L + (long)count * PointerSize > data.Length) return rows;
        for (int i = 0; i < count; i++)
        {
            int at = 4 + i * PointerSize;
            var pointer = new ObjectPointer(BitConverter.ToInt32(data, at), BitConverter.ToInt64(data, at + 4));
            if (index.RowFor(owner, pointer) is { } row) rows.Add(row);
        }
        return rows;
    }
}
