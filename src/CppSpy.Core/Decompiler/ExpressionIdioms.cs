namespace CppSpy.Core.Decompiler;

internal static class ExpressionIdioms
{
    public static List<Node> Run(List<Node> body, IdiomLookup lookup)
    {
        var copy = NodeTree.Clone(body);
        ListIdioms.Fold(copy, lookup);
        return copy;
    }
}
