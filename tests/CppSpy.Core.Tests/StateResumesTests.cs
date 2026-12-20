using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class StateResumesTests
{
    private static readonly Dictionary<string, Expr> Tests = new(StringComparer.Ordinal);

    private static Expr Test(string name) => Tests.TryGetValue(name, out var test) ? test : Tests[name] = new CallExpr(new NativeTarget(name), []);

    private static Node Use(string name) => new StmtNode(new ExprStmt(Test(name)));

    private static Cmp StateIs(Var state, long value) => new(Cc.Eq, new VarRef(state), new Const(value), 32);

    private static Cmp StateIsNot(Var state, long value) => new(Cc.Ne, new VarRef(state), new Const(value), 32);

    private static List<Node> Resumable(Var state, Block label, bool endsFlow = true)
    {
        var behind = endsFlow ? new List<Node> { Use("Behind"), new ReturnNode(null) } : new List<Node> { Use("Behind") };
        return
        [
            new IfNode(StateIsNot(state, 1), [new IfNode(StateIs(state, 0), [Use("Ahead"), new LabelNode(label), .. behind], null), new ReturnNode(null)], null),
            Use("Resume"),
            new GotoNode(label),
        ];
    }

    [Fact]
    public void ResumeBecomesElseChainWithSharedTail()
    {
        var state = new Var(RegClass.Int, 0);
        var label = new Block(0x10);
        var body = Resumable(state, label);

        StateResumes.Fold(body);

        Assert.Equal(3, body.Count);
        var resume = Assert.IsType<IfNode>(body[0]);
        Assert.Equal(StateIs(state, 1), resume.Cond);
        Assert.IsType<StmtNode>(Assert.Single(resume.Then));
        var chain = Assert.IsType<IfNode>(Assert.Single(resume.Else!));
        Assert.Equal(StateIs(state, 0), chain.Cond);
        Assert.Single(chain.Then);
        Assert.IsType<ReturnNode>(Assert.Single(chain.Else!));
        Assert.IsType<StmtNode>(body[1]);
        Assert.IsType<ReturnNode>(body[2]);
    }

    [Fact]
    public void FoldsTruncatedStateReads()
    {
        var state = new Var(RegClass.Int, 0);
        var label = new Block(0x10);
        var body = Resumable(state, label);
        var outer = Assert.IsType<IfNode>(body[0]);
        outer.Cond = new Cmp(Cc.Ne, new Trunc(new VarRef(state), 32), new Const(1), 32);
        var inner = Assert.IsType<IfNode>(outer.Then[0]);
        inner.Cond = new Cmp(Cc.Eq, new Trunc(new VarRef(state), 32), new Const(0), 32);

        StateResumes.Fold(body);

        Assert.Equal(3, body.Count);
        var resume = Assert.IsType<IfNode>(body[0]);
        Assert.Equal(new Cmp(Cc.Eq, new Trunc(new VarRef(state), 32), new Const(1), 32), resume.Cond);
    }

    [Fact]
    public void KeepsStatesOfDifferentVariables()
    {
        var state = new Var(RegClass.Int, 0);
        var other = new Var(RegClass.Int, 1);
        var label = new Block(0x10);
        var body = Resumable(state, label);
        var inner = Assert.IsType<IfNode>(Assert.IsType<IfNode>(body[0]).Then[0]);
        inner.Cond = StateIs(other, 0);

        StateResumes.Fold(body);

        Assert.Equal(3, body.Count);
    }

    [Fact]
    public void KeepsLabelWithOtherJumps()
    {
        var state = new Var(RegClass.Int, 0);
        var label = new Block(0x10);
        var body = Resumable(state, label);
        body.Insert(1, new GotoNode(label));

        StateResumes.Fold(body);

        Assert.Equal(4, body.Count);
    }

    [Fact]
    public void KeepsTailThatCanFallThrough()
    {
        var state = new Var(RegClass.Int, 0);
        var label = new Block(0x10);
        var body = Resumable(state, label, endsFlow: false);

        StateResumes.Fold(body);

        Assert.Equal(3, body.Count);
    }

    [Fact]
    public void KeepsEqualStateValues()
    {
        var state = new Var(RegClass.Int, 0);
        var label = new Block(0x10);
        var body = Resumable(state, label);
        var inner = Assert.IsType<IfNode>(Assert.IsType<IfNode>(body[0]).Then[0]);
        inner.Cond = StateIs(state, 1);

        StateResumes.Fold(body);

        Assert.Equal(3, body.Count);
    }
}
