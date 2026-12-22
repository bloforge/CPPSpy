namespace CppSpy.Core.Decompiler;

public sealed class DelegateAssign : Stmt
{
    public DelegateAssign(Expr target, Expr handler, bool add) { Target = target; Handler = handler; Add = add; }
    public Expr Target { get; set; }
    public Expr Handler { get; set; }
    public bool Add { get; }
    public override void MapExprs(Func<Expr, Expr> mapper) { Target = mapper(Target); Handler = mapper(Handler); }
    public override IEnumerable<Expr> Operands() { yield return Target; yield return Handler; }
    public override void EachOperand(Action<Expr> visitor) { visitor(Target); visitor(Handler); }
    public override bool HasSideEffects => true;
}
