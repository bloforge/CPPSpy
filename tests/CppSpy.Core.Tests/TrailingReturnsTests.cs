using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class TrailingReturnsTests
{
    private static Node Stmt(long value) => new CommentNode(value.ToString());

    [Fact]
    public void FinalVoidReturnIsRemoved()
    {
        var body = new List<Node> { Stmt(1), new ReturnNode(null) };
        TrailingReturns.Fold(body);
        Assert.Single(body);
    }

    [Fact]
    public void BranchThatReturnsBeforeTheRestBecomesElse()
    {
        var then = new List<Node> { Stmt(1), new ReturnNode(null) };
        var body = new List<Node> { new IfNode(new Const(1), then, null), Stmt(2), Stmt(3) };
        TrailingReturns.Fold(body);
        var ifNode = Assert.IsType<IfNode>(Assert.Single(body));
        Assert.Single(ifNode.Then);
        Assert.Equal(2, ifNode.Else!.Count);
    }

    [Fact]
    public void BranchWithGotoIsLeftAlone()
    {
        var then = new List<Node> { new GotoNode(new Block(0)), new ReturnNode(null) };
        var body = new List<Node> { new IfNode(new Const(1), then, null), Stmt(2) };
        TrailingReturns.Fold(body);
        Assert.Equal(2, body.Count);
        Assert.Null(((IfNode)body[0]).Else);
    }

    [Fact]
    public void ReturnWithValueIsKept()
    {
        var body = new List<Node> { Stmt(1), new ReturnNode(new Const(0)) };
        TrailingReturns.Fold(body);
        Assert.Equal(2, body.Count);
    }
}
