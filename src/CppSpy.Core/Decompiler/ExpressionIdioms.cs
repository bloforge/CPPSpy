namespace CppSpy.Core.Decompiler;

internal static class ExpressionIdioms
{
    public static List<Node> Run(List<Node> body, IdiomLookup lookup)
    {
        var copy = NodeTree.Clone(body);
        EmptyChecks.Remove(copy);
        ListIdioms.Fold(copy, lookup);
        LambdaCaches.Fold(copy, lookup);
        SingleUseTemps.Fold(copy, lookup);
        ObjectInitializers.Fold(copy, lookup);
        return copy;
    }
}
