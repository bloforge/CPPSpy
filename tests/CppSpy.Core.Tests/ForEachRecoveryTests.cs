using CppSpy.Core.Decompiler;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class ForEachRecoveryTests
{
    private readonly Var _list = Local("list"), _enumerator = Local("enumerator"), _moved = Local("moved"), _item = Local("item");

    private static StmtNode Statement(Stmt statement) => new(statement);

    private StmtNode DisposeCall() => Statement(new ExprStmt(Call(Dispose, new AddrOf(new VarRef(_enumerator)))));

    private List<Node> LoopBody(params Node[] extra)
    {
        var body = new List<Node>
        {
            Statement(new Assign(_moved, Call(MoveNext, new AddrOf(new VarRef(_enumerator))))),
            new IfNode(new Cmp(Cc.Eq, new VarRef(_moved), new Const(0)), new List<Node> { new BreakNode() }, null),
            Statement(new Assign(_item, new FieldAccess(new VarRef(_enumerator), CurrentField, 8))),
            Statement(new ExprStmt(Call(Consume, new VarRef(_item)))),
        };
        body.AddRange(extra);
        return body;
    }

    private List<Node> Method(List<Node> loopBody, List<Node> handler, params Node[] after)
    {
        var nodes = new List<Node>
        {
            Statement(new Assign(_enumerator, Call(GetEnumerator, new VarRef(_list)))),
            new TryNode(new List<Node> { new WhileNode(null, loopBody) }, handler, HandlerKind.Cleanup, 0x1000),
            DisposeCall(),
        };
        nodes.AddRange(after);
        return nodes;
    }

    private static void Recover(List<Node> nodes) => ForEachRecovery.Run(nodes, Context(new IrFunction { Addr = 0x1000 }));

    [Fact]
    public void LoopInsideDisposeFinallyBecomesForEach()
    {
        var nodes = Method(LoopBody(), new List<Node> { DisposeCall(), new RethrowNode() });

        Recover(nodes);

        var loop = Assert.IsType<ForEachNode>(Assert.Single(nodes));
        Assert.Equal(new VarRef(_list), loop.Collection);
        Assert.Same(_item, loop.Item);
        Assert.Single(loop.Body);
    }

    [Fact]
    public void FinallyThatDoesMoreThanDisposeIsKept()
    {
        var nodes = Method(LoopBody(), new List<Node> { DisposeCall(), Statement(new ExprStmt(Call(Other))), new RethrowNode() });

        Recover(nodes);

        Assert.IsType<TryNode>(nodes[1]);
        Assert.DoesNotContain(nodes, node => node is ForEachNode);
    }

    [Fact]
    public void CurrentReadAgainInTheBodyBecomesTheItem()
    {
        var reread = Statement(new ExprStmt(Call(Consume, new FieldAccess(new VarRef(_enumerator), CurrentField, 8))));
        var nodes = Method(LoopBody(reread), new List<Node> { DisposeCall(), new RethrowNode() });

        Recover(nodes);

        var loop = Assert.IsType<ForEachNode>(Assert.Single(nodes));
        var last = Assert.IsType<StmtNode>(loop.Body[^1]);
        Assert.Equal(Call(Consume, new VarRef(_item)), ((ExprStmt)last.Stmt).Value);
    }

    [Fact]
    public void LoopThatPassesTheEnumeratorOnIsKept()
    {
        var passed = Statement(new ExprStmt(Call(Consume, new AddrOf(new VarRef(_enumerator)))));
        var nodes = Method(LoopBody(passed), new List<Node> { DisposeCall(), new RethrowNode() });

        Recover(nodes);

        Assert.DoesNotContain(nodes, node => node is ForEachNode);
        Assert.Contains(nodes, node => node is TryNode);
    }

    [Fact]
    public void CurrentOfUnknownTypeUsedInPlaceIsKept()
    {
        var body = new List<Node>
        {
            Statement(new Assign(_moved, Call(MoveNext, new AddrOf(new VarRef(_enumerator))))),
            new IfNode(new Cmp(Cc.Eq, new VarRef(_moved), new Const(0)), new List<Node> { new BreakNode() }, null),
            Statement(new ExprStmt(Call(Consume, new FieldAccess(new VarRef(_enumerator), CurrentField, 8)))),
            DisposeCall(),
        };
        var nodes = Method(body, new List<Node> { DisposeCall(), new RethrowNode() });

        Recover(nodes);

        var tryNode = Assert.IsType<TryNode>(nodes[1]);
        Assert.Equal(4, ((WhileNode)tryNode.Body[0]).Body.Count);
    }

    [Fact]
    public void MoveNextResultUsedElsewhereIsKept()
    {
        var nodes = Method(LoopBody(), new List<Node> { DisposeCall(), new RethrowNode() }, Statement(new ExprStmt(Call(Consume, new VarRef(_moved)))));

        Recover(nodes);

        Assert.DoesNotContain(nodes, node => node is ForEachNode);
    }

    [Fact]
    public void ConditionedLoopStillBecomesForEach()
    {
        var body = new List<Node>
        {
            Statement(new Assign(_item, new FieldAccess(new VarRef(_enumerator), CurrentField, 8))),
            Statement(new ExprStmt(Call(Consume, new VarRef(_item)))),
        };
        var nodes = new List<Node>
        {
            Statement(new Assign(_enumerator, Call(GetEnumerator, new VarRef(_list)))),
            new WhileNode(Call(MoveNext, new AddrOf(new VarRef(_enumerator))), body),
            DisposeCall(),
        };

        Recover(nodes);

        Assert.IsType<ForEachNode>(Assert.Single(nodes));
    }

    [Fact]
    public void CopiedEnumeratorIsFollowedToItsSource()
    {
        var copy = Local("copy");
        var body = new List<Node>
        {
            Statement(new Assign(_moved, Call(MoveNext, new AddrOf(new VarRef(copy))))),
            new IfNode(new BoolNot(new VarRef(_moved)), new List<Node> { new BreakNode() }, null),
            Statement(new Assign(_item, new FieldAccess(new VarRef(copy), CurrentField, 8))),
        };
        var nodes = new List<Node>
        {
            Statement(new Assign(_enumerator, Call(GetEnumerator, new VarRef(_list)))),
            Statement(new StoreStmt(new VarRef(copy), new VarRef(_enumerator), 24) { IsLValue = true }),
            new TryNode(new List<Node> { new WhileNode(null, body) }, new List<Node> { Statement(new ExprStmt(Call(Dispose, new AddrOf(new VarRef(copy))))), new RethrowNode() }, HandlerKind.Cleanup, 0x1000),
            Statement(new ExprStmt(Call(Dispose, new AddrOf(new VarRef(copy))))),
        };

        Recover(nodes);

        var loop = Assert.IsType<ForEachNode>(Assert.Single(nodes));
        Assert.Empty(loop.Body);
    }
}
