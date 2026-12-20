using CppSpy.Core.Decompiler;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class JoinTailsTests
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
    public void SharedTailThatFallsIntoTheJoinIsCopiedIntoTheOtherArm()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var x = Local("x");
        var y = Local("y");
        var entry = Block(function, 0x1000);
        var first = Block(function, 0x1010);
        var inner = Block(function, 0x1020);
        var tail = Block(function, 0x1030);
        var second = Block(function, 0x1040);
        var join = Block(function, 0x1050);
        var done = Block(function, 0x1060);

        Add(entry, new CondJump(new Cmp(Cc.Ne, new VarRef(x), new Const(0)), first, second));
        Add(first, new ExprStmt(Call(Other)));
        Add(first, new CondJump(new Cmp(Cc.Ne, new VarRef(y), new Const(0)), inner, tail));
        Add(inner, new ExprStmt(Call(Other)));
        Add(inner, new Jump(tail));
        Add(tail, new ExprStmt(Call(Consume, new VarRef(x))));
        Add(tail, new Jump(join));
        Add(second, new ExprStmt(Call(Other)));
        Add(second, new CondJump(new Cmp(Cc.Ne, new VarRef(y), new Const(0)), tail, join));
        Add(join, new ExprStmt(Call(Other)));
        Add(join, new Jump(done));
        Add(done, new Return());
        CfgEdit.Relink(function);

        var nodes = new Structurer(function).Run();

        var all = Flatten(nodes).ToList();
        Assert.DoesNotContain(all, node => node is GotoNode);
        Assert.Equal(3, all.Count(node => node is StmtNode { Stmt: ExprStmt { Value: CallExpr { Target: ManagedTarget { MethodIndex: Consume } } } }));
    }

    [Fact]
    public void TailThatContinuesPastTheJoinIsNotCopied()
    {
        var function = new IrFunction { Addr = 0x1000 };
        var x = Local("x");
        var y = Local("y");
        var entry = Block(function, 0x1000);
        var first = Block(function, 0x1010);
        var tail = Block(function, 0x1020);
        var second = Block(function, 0x1030);
        var join = Block(function, 0x1040);
        var done = Block(function, 0x1050);

        Add(entry, new CondJump(new Cmp(Cc.Ne, new VarRef(x), new Const(0)), first, second));
        Add(first, new ExprStmt(Call(Other)));
        Add(first, new CondJump(new Cmp(Cc.Ne, new VarRef(y), new Const(0)), done, tail));
        Add(tail, new ExprStmt(Call(Consume, new VarRef(x))));
        Add(tail, new Jump(join));
        Add(second, new ExprStmt(Call(Other)));
        Add(second, new CondJump(new Cmp(Cc.Ne, new VarRef(y), new Const(0)), tail, join));
        Add(join, new ExprStmt(Call(Other)));
        Add(join, new Jump(done));
        Add(done, new Return());
        CfgEdit.Relink(function);

        var nodes = new Structurer(function).Run();

        Assert.Contains(Flatten(nodes), node => node is GotoNode);
    }
}
