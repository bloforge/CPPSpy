using CppSpy.Core.Decompiler;
using static CppSpy.Core.Tests.ForEachFixture;

namespace CppSpy.Core.Tests;

public class TryRegionHeadTests
{
    private static List<Node> Structure(bool sideThrows, bool typed = true)
    {
        var function = new IrFunction { Addr = 0x1000 };
        var flag = Local("flag");
        var value = Local("value");
        var entry = Block(function, 0x1000);
        var first = Block(function, 0x1010);
        var side = Block(function, 0x1020);
        var join = Block(function, 0x1030);
        var done = Block(function, 0x1040);
        var pad = Block(function, 0x1050, HandlerKind.Catch);
        pad.CatchType = typed ? 0 : -1;

        Add(entry, new CondJump(new Cmp(Cc.Eq, new VarRef(flag), new Const(0)), first, side));
        first.Unwind = pad;
        Add(first, new ExprStmt(Call(Other)));
        Add(first, new Jump(join));
        if (sideThrows) Add(side, new ExprStmt(Call(Dispose)));
        else Add(side, new Assign(value, new Const(1)));
        Add(side, new Jump(join));
        join.Unwind = pad;
        Add(join, new ExprStmt(Call(Consume, new VarRef(value))));
        Add(join, new Jump(done));
        Add(done, new Return());
        Add(pad, new ExprStmt(Call(MoveNext)));
        Add(pad, new Jump(done));
        CfgEdit.Relink(function);
        return new Structurer(function).Run();
    }

    [Fact]
    public void RegionStartsAtTheBranchWhenTheSidePathCannotThrow()
    {
        var nodes = Structure(sideThrows: false);

        Assert.IsType<TryNode>(nodes[0]);
        Assert.DoesNotContain(nodes, node => node is CommentNode);
    }

    [Fact]
    public void UntypedPadKeepsItsOwnRegion()
    {
        var nodes = Structure(sideThrows: false, typed: false);

        Assert.IsNotType<TryNode>(nodes[0]);
    }

    [Fact]
    public void RegionIsNotWidenedOverCodeThatCanThrow()
    {
        var nodes = Structure(sideThrows: true);

        Assert.IsNotType<TryNode>(nodes[0]);
    }
}
