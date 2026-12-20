using CppSpy.Core.Decompiler;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class LoopGuardsTests
{
    [Fact]
    public void TrailingExitAfterConditionalBodyBecomesLeadingGuard()
    {
        var moved = Local("moved");
        var loop = new WhileNode(null, new List<Node>
        {
            new StmtNode(new Assign(moved, Call(MoveNext))),
            new IfNode(new VarRef(moved), new List<Node> { new StmtNode(new ExprStmt(Call(Other))), new ContinueNode() }, null),
            new BreakNode(),
        });
        var nodes = new List<Node> { loop };

        LoopGuards.Run(nodes);

        Assert.Equal(3, loop.Body.Count);
        Assert.IsType<StmtNode>(loop.Body[0]);
        var guard = Assert.IsType<IfNode>(loop.Body[1]);
        Assert.Equal(new BoolNot(new VarRef(moved)), guard.Cond);
        Assert.Single(guard.Then);
        Assert.IsType<BreakNode>(guard.Then[0]);
        Assert.Null(guard.Else);
        var body = Assert.IsType<StmtNode>(loop.Body[2]);
        Assert.Equal(Call(Other), ((ExprStmt)body.Stmt).Value);
    }

    [Fact]
    public void BodyThatFallsIntoTheExitIsUnchanged()
    {
        var moved = Local("moved");
        var body = new List<Node>
        {
            new IfNode(new VarRef(moved), new List<Node> { new StmtNode(new ExprStmt(Call(Other))) }, null),
            new BreakNode(),
        };
        var loop = new WhileNode(null, body);

        LoopGuards.Run(new List<Node> { loop });

        Assert.Same(body, loop.Body);
        Assert.IsType<IfNode>(loop.Body[0]);
    }

    [Fact]
    public void BodyEndingInReturnBecomesGuard()
    {
        var moved = Local("moved");
        var loop = new WhileNode(null, new List<Node>
        {
            new IfNode(new VarRef(moved), new List<Node> { new StmtNode(new ExprStmt(Call(Other))), new ReturnNode(null) }, null),
            new BreakNode(),
        });

        LoopGuards.Run(new List<Node> { loop });

        Assert.Equal(3, loop.Body.Count);
        Assert.IsType<BreakNode>(Assert.IsType<IfNode>(loop.Body[0]).Then[0]);
        Assert.IsType<ReturnNode>(loop.Body[2]);
    }

    [Fact]
    public void LoopWithConditionIsUnchanged()
    {
        var moved = Local("moved");
        var body = new List<Node> { new IfNode(new VarRef(moved), new List<Node> { new ContinueNode() }, null), new BreakNode() };
        var loop = new WhileNode(new VarRef(moved), body);

        LoopGuards.Run(new List<Node> { loop });

        Assert.Same(body, loop.Body);
        Assert.Equal(2, loop.Body.Count);
    }
}
