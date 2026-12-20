using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class EmptyChecksTests
{
    private static Expr ClassReady(int type) => new Cmp(Cc.Eq, new Load(new Bin(BinOp.Add, new ClassOf(type), new Const(228)), 4), new Const(0, 32), 32);

    [Fact]
    public void EmptyClassInitCheckIsRemoved()
    {
        var inner = new List<Node> { new IfNode(ClassReady(3), new List<Node>(), null), new ReturnNode(null) };
        var body = new List<Node> { new IfNode(new VarRef(new Var(RegClass.Int, 0)), inner, null) };
        EmptyChecks.Remove(body);
        Assert.IsType<ReturnNode>(Assert.Single(inner));
    }

    [Fact]
    public void CheckWithBodyStays()
    {
        var body = new List<Node> { new IfNode(ClassReady(3), new List<Node> { new ReturnNode(null) }, null) };
        EmptyChecks.Remove(body);
        Assert.Single(body);
    }

    [Fact]
    public void CheckThatCallsStays()
    {
        var call = new CallExpr(new ManagedTarget(1), new List<Expr>());
        var body = new List<Node> { new IfNode(new BoolAnd(ClassReady(3), call), new List<Node>(), null) };
        EmptyChecks.Remove(body);
        Assert.Single(body);
    }

    [Fact]
    public void EmptyCheckOfOtherMemoryStays()
    {
        var body = new List<Node> { new IfNode(new Cmp(Cc.Eq, new Load(new VarRef(new Var(RegClass.Int, 0)), 4), new Const(0)), new List<Node>(), null) };
        EmptyChecks.Remove(body);
        Assert.Single(body);
    }
}
