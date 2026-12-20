namespace CppSpy.Core.Decompiler;

internal sealed class IdiomLookup
{
    public Func<int, string?> ListField { get; init; } = _ => null;
    public Func<CallExpr, string?> ListMethod { get; init; } = _ => null;
    public Func<int, string, List<Expr>, CallExpr?> ListCall { get; init; } = (_, _, _) => null;
    public Func<CallExpr, bool> IsArrayClear { get; init; } = _ => false;
    public Func<Var, bool> IsReference { get; init; } = _ => false;
    public Func<Var, bool> IsMovable { get; init; } = _ => true;
    public Func<int, bool> IsLambdaCache { get; init; } = _ => false;
    public Func<int, bool> IsLambdaSingleton { get; init; } = _ => false;
    public Func<CallExpr, bool> IsSetter { get; init; } = _ => false;
}
