using CppSpy.Core.Decompiler;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class TryShapeTests
{
    private static TryNode Try(HandlerKind kind, List<Node> handler) =>
        new(new List<Node> { new CommentNode("body") }, handler, kind, 0x1000);

    [Fact]
    public void CleanupEndingInRethrowIsFinally()
    {
        var tryNode = Try(HandlerKind.Cleanup, new List<Node> { new CommentNode("release"), new RethrowNode() });

        Assert.True(TryShape.IsFinally(tryNode));
        var body = TryShape.FinallyBody(tryNode);
        Assert.Single(body);
        Assert.IsType<CommentNode>(body[0]);
    }

    [Fact]
    public void CatchHandlerIsNotFinally()
    {
        var tryNode = Try(HandlerKind.Catch, new List<Node> { new CommentNode("handle"), new RethrowNode() });

        Assert.False(TryShape.IsFinally(tryNode));
    }

    [Fact]
    public void CleanupWithoutTrailingRethrowIsNotFinally()
    {
        var tryNode = Try(HandlerKind.Cleanup, new List<Node> { new RethrowNode(), new CommentNode("after") });

        Assert.False(TryShape.IsFinally(tryNode));
    }

    [Fact]
    public void EmptyCleanupHandlerIsNotFinally()
    {
        var tryNode = Try(HandlerKind.Cleanup, new List<Node>());

        Assert.False(TryShape.IsFinally(tryNode));
    }

    [Theory]
    [MemberData(nameof(JumpNodes))]
    public void JumpInsideCleanupBlocksFinally(Func<Node> jump)
    {
        var tryNode = Try(HandlerKind.Cleanup, new List<Node> { jump(), new RethrowNode() });

        Assert.False(TryShape.IsFinally(tryNode));
    }

    [Fact]
    public void JumpNestedInsideIfBlocksFinally()
    {
        var nested = new IfNode(null!, new List<Node> { new CommentNode("a") }, new List<Node> { new ReturnNode(null) });
        var tryNode = Try(HandlerKind.Cleanup, new List<Node> { nested, new RethrowNode() });

        Assert.False(TryShape.IsFinally(tryNode));
    }

    [Fact]
    public void JumpNestedInsideSwitchCaseBlocksFinally()
    {
        var switchNode = new SwitchNode(null!, new List<SwitchCase> { new(new List<long> { 1 }, new List<Node> { new BreakNode() }) }, null);
        var tryNode = Try(HandlerKind.Cleanup, new List<Node> { switchNode, new RethrowNode() });

        Assert.False(TryShape.IsFinally(tryNode));
    }

    [Fact]
    public void NestedLoopWithoutJumpStaysFinally()
    {
        var loop = new WhileNode(null, new List<Node> { new CommentNode("step") });
        var tryNode = Try(HandlerKind.Cleanup, new List<Node> { loop, new CommentNode("end"), new RethrowNode() });

        Assert.True(TryShape.IsFinally(tryNode));
        Assert.Equal(2, TryShape.FinallyBody(tryNode).Count);
    }

    public static IEnumerable<object[]> JumpNodes()
    {
        yield return new object[] { (Func<Node>)(() => new ReturnNode(null)) };
        yield return new object[] { (Func<Node>)(() => new BreakNode()) };
        yield return new object[] { (Func<Node>)(() => new ContinueNode()) };
        yield return new object[] { (Func<Node>)(() => new GotoNode(null!)) };
        yield return new object[] { (Func<Node>)(() => new RethrowNode()) };
    }

    private static StmtNode Release() => new(new ExprStmt(new CallExpr(new ManagedTarget(7), new List<Expr> { new Const(1) })));

    private static TryNode Finally(params Node[] body) =>
        new(body.ToList(), new List<Node> { Release(), new RethrowNode() }, HandlerKind.Cleanup, 0x1000);

    [Fact]
    public void CopyOfTheFinallyAfterTheTryIsCounted()
    {
        var tryNode = Finally(new CommentNode("body"));
        var siblings = new List<Node> { tryNode, Release(), new CommentNode("after") };

        Assert.Equal(1, TryShape.TrailingCopy(tryNode, siblings, 1));
    }

    [Fact]
    public void FinallyWithoutACopyAfterItIsNotCounted()
    {
        var tryNode = Finally(new CommentNode("body"));
        var siblings = new List<Node> { tryNode, new CommentNode("after") };

        Assert.Equal(0, TryShape.TrailingCopy(tryNode, siblings, 1));
    }

    [Fact]
    public void ReturnInsideTheTryBlocksTheCopy()
    {
        var tryNode = Finally(new ReturnNode(null));
        var siblings = new List<Node> { tryNode, Release() };

        Assert.Equal(0, TryShape.TrailingCopy(tryNode, siblings, 1));
    }

    [Fact]
    public void BreakOfALoopInsideTheTryKeepsTheCopy()
    {
        var tryNode = Finally(new WhileNode(null, new List<Node> { new BreakNode() }));
        var siblings = new List<Node> { tryNode, Release() };

        Assert.Equal(1, TryShape.TrailingCopy(tryNode, siblings, 1));
    }

    [Fact]
    public void BreakOutOfTheTryBlocksTheCopy()
    {
        var tryNode = Finally(new BreakNode());
        var siblings = new List<Node> { tryNode, Release() };

        Assert.Equal(0, TryShape.TrailingCopy(tryNode, siblings, 1));
    }
}
