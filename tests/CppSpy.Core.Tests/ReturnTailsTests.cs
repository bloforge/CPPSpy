using CppSpy.Core.Decompiler;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class ReturnTailsTests
{
    private static IEnumerable<Node> Flatten(IEnumerable<Node> nodes)
    {
        foreach (var node in nodes)
        {
            yield return node;
            var children = node switch
            {
                IfNode ifNode => ifNode.Then.Concat(ifNode.Else ?? new List<Node>()),
                WhileNode whileNode => whileNode.Body,
                TryNode tryNode => tryNode.Body.Concat(tryNode.Handler),
                _ => Enumerable.Empty<Node>(),
            };
            foreach (var child in Flatten(children)) yield return child;
        }
    }

    [Fact]
    public void SharedBlockThatOnlyReturnsIsCopiedInsteadOfJumpedTo()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var x = Local("x");
        var y = Local("y");
        var entry = Block(function, 0x1000);
        var middle = Block(function, 0x1010);
        var rest = Block(function, 0x1020);
        var tail = Block(function, 0x1030);
        var done = Block(function, 0x1040);

        Add(entry, new CondJump(new Cmp(Cc.Ne, new VarRef(x), new Const(0)), middle, tail));
        Add(middle, new CondJump(new Cmp(Cc.Ne, new VarRef(y), new Const(0)), rest, tail));
        Add(rest, new ExprStmt(Call(Other)));
        Add(rest, new Jump(done));
        Add(tail, new ExprStmt(Call(Consume, new VarRef(x))));
        Add(tail, new Jump(done));
        Add(done, new Return());
        CfgEdit.Relink(function);

        var nodes = new Structurer(function).Run();

        var all = Flatten(nodes).ToList();
        Assert.DoesNotContain(all, node => node is GotoNode);
        Assert.DoesNotContain(all, node => node is LabelNode);
        Assert.Equal(2, all.Count(node => node is StmtNode { Stmt: ExprStmt { Value: CallExpr { Target: ManagedTarget { MethodIndex: Consume } } } }));
        Assert.Equal(2, all.Count(node => node is ReturnNode));
    }

    [Fact]
    public void SharedBlockThatContinuesPastItsExitIsStillAGoto()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var x = Local("x");
        var y = Local("y");
        var entry = Block(function, 0x1000);
        var middle = Block(function, 0x1010);
        var rest = Block(function, 0x1020);
        var tail = Block(function, 0x1030);
        var after = Block(function, 0x1040);
        var done = Block(function, 0x1050);

        Add(entry, new CondJump(new Cmp(Cc.Ne, new VarRef(x), new Const(0)), middle, tail));
        Add(middle, new CondJump(new Cmp(Cc.Ne, new VarRef(y), new Const(0)), rest, tail));
        Add(rest, new ExprStmt(Call(Other)));
        Add(rest, new Jump(done));
        Add(tail, new ExprStmt(Call(Consume, new VarRef(x))));
        Add(tail, new Jump(after));
        Add(after, new ExprStmt(Call(Other)));
        Add(after, new Jump(done));
        Add(done, new Return());
        CfgEdit.Relink(function);

        var nodes = new Structurer(function).Run();

        Assert.Contains(Flatten(nodes), node => node is GotoNode);
    }
}
