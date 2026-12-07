using System.Text;

namespace CppSpy.Core.Assets;

public static class SceneHierarchy
{
    private const int MaxDepth = 256;
    private const int TransformClassId = 4;
    private const int RectTransformClassId = 224;

    public static IReadOnlyList<HierarchyNode> Build(SerializedFile file, CancellationToken token = default)
    {
        var ordered = new List<(long PathId, TransformInfo Info)>();
        var transforms = new Dictionary<long, TransformInfo>();
        foreach (var obj in file.Objects)
        {
            if (obj.ClassId is not (TransformClassId or RectTransformClassId)) continue;
            var bytes = file.ObjectBytes(obj);
            if (!bytes.IsOk) continue;
            var info = TransformInfo.Read(bytes.Value!, file.BigEndian);
            if (!info.IsOk || !transforms.TryAdd(obj.PathId, info.Value!)) continue;
            ordered.Add((obj.PathId, info.Value!));
        }

        var builder = new Builder(file, transforms, token);
        var roots = new List<HierarchyNode>();
        foreach (var (pathId, info) in ordered)
        {
            if (info.Father.IsLocal && transforms.ContainsKey(info.Father.PathId)) continue;
            if (!builder.Visited.Contains(pathId)) roots.Add(builder.Node(pathId, 0));
        }
        return roots;
    }

    public static string ToText(IReadOnlyList<HierarchyNode> roots)
    {
        var text = new StringBuilder();
        foreach (var root in roots) AppendText(text, root, 0);
        return text.ToString();
    }

    private static void AppendText(StringBuilder text, HierarchyNode node, int depth)
    {
        text.Append(' ', depth * 2).Append(node.Name).Append(" [").Append(node.PathId).Append("]\n");
        foreach (var child in node.Children) AppendText(text, child, depth + 1);
    }

    private sealed class Builder(SerializedFile file, Dictionary<long, TransformInfo> transforms, CancellationToken token)
    {
        public HashSet<long> Visited { get; } = [];

        public HierarchyNode Node(long pathId, int depth)
        {
            token.ThrowIfCancellationRequested();
            Visited.Add(pathId);
            var info = transforms[pathId];
            var children = new List<HierarchyNode>();
            if (depth < MaxDepth)
            {
                foreach (var child in info.Children)
                {
                    if (!child.IsLocal || !transforms.ContainsKey(child.PathId) || Visited.Contains(child.PathId)) continue;
                    children.Add(Node(child.PathId, depth + 1));
                }
            }
            return new HierarchyNode(pathId, NameOf(info.GameObject), children);
        }

        private string NameOf(ObjectPointer gameObject) =>
            file.ObjectsByPathId.TryGetValue(gameObject.PathId, out var target) ? file.ObjectName(target) : $"missing game object {gameObject.PathId}";
    }
}
