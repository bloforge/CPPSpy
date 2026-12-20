using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class IfElseTernariesTests
{
    private static readonly Var Target = new(RegClass.Int, 0);
    private static readonly Expr Condition = new Cmp(Cc.Lt, new VarRef(new Var(RegClass.Int, 1)), new Const(3));

    [Fact]
    public void SingleAssignmentOnEachSideBecomesOneTernary()
    {
        var body = new List<Node> { Branch(new Assign(Target, new Const(1)), new Assign(Target, new Const(2))) };
        IfElseTernaries.Fold(body);
        var statement = Assert.IsType<StmtNode>(Assert.Single(body));
        var assign = Assert.IsType<Assign>(statement.Stmt);
        Assert.Same(Target, assign.Dst);
        var select = Assert.IsType<Select>(assign.Value);
        Assert.Equal(Condition, select.Cond);
        Assert.Equal(new Const(1), select.IfTrue);
        Assert.Equal(new Const(2), select.IfFalse);
    }

    [Fact]
    public void ReturnOnEachSideBecomesOneReturnOfATernary()
    {
        var first = new Var(RegClass.Int, 2);
        var body = new List<Node>
        {
            new IfNode(Condition, new List<Node> { new ReturnNode(new VarRef(first)) }, new List<Node> { new ReturnNode(new Const(0)) }),
        };
        IfElseTernaries.Fold(body);
        var returned = Assert.IsType<ReturnNode>(Assert.Single(body));
        var select = Assert.IsType<Select>(returned.Value);
        Assert.Equal(new VarRef(first), select.IfTrue);
        Assert.Equal(new Const(0), select.IfFalse);
    }

    [Fact]
    public void DifferentTargetsAreLeftAlone()
    {
        var other = new Var(RegClass.Int, 5);
        var body = new List<Node> { Branch(new Assign(Target, new Const(1)), new Assign(other, new Const(2))) };
        IfElseTernaries.Fold(body);
        Assert.IsType<IfNode>(Assert.Single(body));
    }

    [Fact]
    public void BranchWithTwoStatementsIsLeftAlone()
    {
        var then = new List<Node> { new StmtNode(new Assign(Target, new Const(1))), new StmtNode(new Assign(Target, new Const(3))) };
        var body = new List<Node> { new IfNode(Condition, then, new List<Node> { new StmtNode(new Assign(Target, new Const(2))) }) };
        IfElseTernaries.Fold(body);
        Assert.IsType<IfNode>(Assert.Single(body));
    }

    [Fact]
    public void MissingElseIsLeftAlone()
    {
        var body = new List<Node> { new IfNode(Condition, new List<Node> { new StmtNode(new Assign(Target, new Const(1))) }, null) };
        IfElseTernaries.Fold(body);
        Assert.IsType<IfNode>(Assert.Single(body));
    }

    [Fact]
    public void CallOnOneSideIsLeftAlone()
    {
        var call = new CallExpr(new ManagedTarget(1), new List<Expr>());
        var body = new List<Node> { Branch(new Assign(Target, call), new Assign(Target, new Const(2))) };
        IfElseTernaries.Fold(body);
        Assert.IsType<IfNode>(Assert.Single(body));
    }

    [Fact]
    public void BothSidesBoolConstantsAreLeftAlone()
    {
        var body = new List<Node> { Branch(new Assign(Target, new BoolConst(true)), new Assign(Target, new BoolConst(false))) };
        IfElseTernaries.Fold(body);
        Assert.IsType<IfNode>(Assert.Single(body));
    }

    [Fact]
    public void LongSideIsLeftAlone()
    {
        Expr long_ = new VarRef(new Var(RegClass.Int, 4));
        for (int i = 0; i < 16; i++) long_ = new Bin(BinOp.Add, long_, new Const(i), 64);
        var body = new List<Node> { Branch(new Assign(Target, long_), new Assign(Target, new Const(2))) };
        IfElseTernaries.Fold(body);
        Assert.IsType<IfNode>(Assert.Single(body));
    }

    [Fact]
    public void NestedIfInsideALoopIsFoldedToo()
    {
        var loop = new WhileNode(null, new List<Node> { Branch(new Assign(Target, new Const(1)), new Assign(Target, new Const(2))) });
        var body = new List<Node> { loop };
        IfElseTernaries.Fold(body);
        var inner = Assert.IsType<StmtNode>(Assert.Single(loop.Body));
        Assert.IsType<Select>(Assert.IsType<Assign>(inner.Stmt).Value);
    }

    private static IfNode Branch(Assign whenTrue, Assign whenFalse) =>
        new(Condition, new List<Node> { new StmtNode(whenTrue) }, new List<Node> { new StmtNode(whenFalse) });
}
