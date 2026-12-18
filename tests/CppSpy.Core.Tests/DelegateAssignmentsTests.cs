using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class DelegateAssignmentsTests
{
    private static readonly Var Owner = new(RegClass.Int, 19);
    private static readonly Expr Field = new FieldAccess(new VarRef(Owner), 7, 8);
    private static readonly Expr Handler = new VarRef(new Var(RegClass.Int, 20));

    private static bool? CombineOrRemove(CallExpr call) => call.Target is ManagedTarget { MethodIndex: var index } && index is 1 or 2 ? index == 1 : null;

    private static Node Combine(Var result, int method = 1, Expr? target = null) =>
        new StmtNode(new Assign(result, new CallExpr(new ManagedTarget(method), new List<Expr> { target ?? Field, Handler })));

    private static Node Store(Expr value, Expr? target = null) => new StmtNode(new StoreStmt(target ?? Field, value, 8) { IsLValue = true });

    private static Expr NotNull(Var variable) => new Cmp(Cc.Ne, new VarRef(variable), new NullConst());

    private static DelegateAssign Single(List<Node> body)
    {
        var node = Assert.IsType<StmtNode>(Assert.Single(body));
        return Assert.IsType<DelegateAssign>(node.Stmt);
    }

    [Fact]
    public void FieldStoredThroughNullCheckBecomesAddAssign()
    {
        var combined = new Var(RegClass.Int, 0);
        var body = new List<Node> { Combine(combined), new IfNode(NotNull(combined), new List<Node> { Store(new VarRef(combined)) }, new List<Node> { Store(new NullConst()) }) };
        DelegateAssignments.Fold(body, CombineOrRemove);
        var folded = Single(body);
        Assert.True(folded.Add);
        Assert.Equal(Field, folded.Target);
        Assert.Equal(Handler, folded.Handler);
    }

    [Fact]
    public void CastThroughTemporaryBecomesAddAssign()
    {
        var combined = new Var(RegClass.Int, 0);
        var cast = new Var(RegClass.Int, 1);
        var castCall = new CallExpr(new ManagedTarget(9), new List<Expr> { new VarRef(combined), new Const(0) });
        var body = new List<Node>
        {
            Combine(combined),
            new IfNode(NotNull(combined), new List<Node> { new StmtNode(new Assign(cast, castCall)) }, new List<Node> { new StmtNode(new Assign(cast, new Const(0))) }),
            Store(new VarRef(cast)),
        };
        DelegateAssignments.Fold(body, CombineOrRemove);
        Assert.True(Single(body).Add);
    }

    [Fact]
    public void RemoveBecomesSubtractAssign()
    {
        var combined = new Var(RegClass.Int, 0);
        var body = new List<Node> { Combine(combined, method: 2), new IfNode(NotNull(combined), new List<Node> { Store(new VarRef(combined)) }, new List<Node> { Store(new NullConst()) }) };
        DelegateAssignments.Fold(body, CombineOrRemove);
        Assert.False(Single(body).Add);
    }

    [Fact]
    public void ResultUsedLaterIsLeftAlone()
    {
        var combined = new Var(RegClass.Int, 0);
        var body = new List<Node>
        {
            Combine(combined),
            new IfNode(NotNull(combined), new List<Node> { Store(new VarRef(combined)) }, new List<Node> { Store(new NullConst()) }),
            new ReturnNode(new VarRef(combined)),
        };
        DelegateAssignments.Fold(body, CombineOrRemove);
        Assert.Equal(3, body.Count);
    }

    [Fact]
    public void StoreToAnotherFieldIsLeftAlone()
    {
        var combined = new Var(RegClass.Int, 0);
        var other = new FieldAccess(new VarRef(Owner), 8, 8);
        var body = new List<Node> { Combine(combined), new IfNode(NotNull(combined), new List<Node> { Store(new VarRef(combined), other) }, new List<Node> { Store(new NullConst(), other) }) };
        DelegateAssignments.Fold(body, CombineOrRemove);
        Assert.Equal(2, body.Count);
    }

    [Fact]
    public void OtherCallsAreLeftAlone()
    {
        var combined = new Var(RegClass.Int, 0);
        var body = new List<Node> { Combine(combined, method: 5), new IfNode(NotNull(combined), new List<Node> { Store(new VarRef(combined)) }, new List<Node> { Store(new NullConst()) }) };
        DelegateAssignments.Fold(body, CombineOrRemove);
        Assert.Equal(2, body.Count);
    }

    [Fact]
    public void NestedBlocksAreFolded()
    {
        var combined = new Var(RegClass.Int, 0);
        var inner = new List<Node> { Combine(combined), new IfNode(NotNull(combined), new List<Node> { Store(new VarRef(combined)) }, new List<Node> { Store(new NullConst()) }) };
        var body = new List<Node> { new IfNode(new VarRef(Owner), inner, null) };
        DelegateAssignments.Fold(body, CombineOrRemove);
        Assert.IsType<DelegateAssign>(Assert.IsType<StmtNode>(Assert.Single(inner)).Stmt);
    }
}
