using CppSpy.Core.Analysis;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Explorer;

public static class SearchPool
{
    public static IReadOnlyList<ExplorerNode> Rank(IEnumerable<ExplorerNode> pool, string query, int limit)
    {
        query = query.Trim();
        if (query.Length == 0 || limit <= 0) return Array.Empty<ExplorerNode>();
        return pool
            .Select(node => (Score: NameRank.Score(node.Title, query), Node: node))
            .Where(hit => hit.Score is not null)
            .OrderBy(hit => hit.Score)
            .Take(limit)
            .Select(hit => hit.Node)
            .ToList();
    }

    public static IReadOnlyList<ExplorerNode> Build(BinaryImage image)
    {
        var pool = new List<ExplorerNode>();
        if (image.Il2Cpp is { } program)
        {
            CodeTextIndex.PrepareNames(program);
            for (int typeIndex = 0; typeIndex < program.Types.Length; typeIndex++) pool.Add(ExplorerBuilder.TypeLeaf(program, typeIndex));
            for (int methodIndex = 0; methodIndex < program.Methods.Length; methodIndex++) pool.Add(ExplorerBuilder.MethodLeaf(program, methodIndex));
            for (int fieldIndex = 0; fieldIndex < program.Meta.Fields.Length; fieldIndex++)
                if (ExplorerBuilder.FieldLeaf(program, fieldIndex) is { } field) pool.Add(field);
            for (int literal = 0; literal < program.Meta.StringLiterals.Length; literal++)
                pool.Add(new ExplorerNode { Kind = NodeKind.Literal, Title = ExplorerBuilder.Preview(program.Meta.GetStringLiteral(literal)), Tag = new LiteralTag(literal) });
        }
        foreach (var function in image.Functions) pool.Add(ExplorerBuilder.FunctionLeaf(function));
        foreach (var detectedString in image.Strings) pool.Add(ExplorerBuilder.StringLeaf(detectedString));
        return pool;
    }
}
