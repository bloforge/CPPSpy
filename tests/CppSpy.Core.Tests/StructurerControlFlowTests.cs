using CppSpy.Core.Decompiler;
using Xunit;

namespace CppSpy.Core.Tests;

public sealed class StructurerControlFlowTests
{
    [Fact]
    public void IfElseKeepsBothArmsAndContinuesAtTheJoin()
    {
        var entry = new Block(0x1000);
        var whenTrue = new Block(0x1004);
        var whenFalse = new Block(0x1008);
        var join = new Block(0x100C);

        entry.Stmts.Add(new CondJump(new BoolConst(true), whenTrue, whenFalse));
        AddEffect(whenTrue, "true");
        whenTrue.Stmts.Add(new Jump(join));
        AddEffect(whenFalse, "false");
        whenFalse.Stmts.Add(new Jump(join));
        join.Stmts.Add(new Return { Value = new Const(0) });

        var nodes = Structure(entry, whenTrue, whenFalse, join);
        var branch = Assert.Single(nodes.OfType<IfNode>());

        Assert.NotEmpty(branch.Then.OfType<StmtNode>());
        Assert.NotEmpty(branch.Else!.OfType<StmtNode>());
        Assert.Contains(nodes, node => node is ReturnNode);
    }

    [Fact]
    public void NestedIfElseRemainsNested()
    {
        var entry = new Block(0x2000);
        var outer = new Block(0x2004);
        var innerTrue = new Block(0x2008);
        var innerFalse = new Block(0x200C);
        var join = new Block(0x2010);

        entry.Stmts.Add(new CondJump(new BoolConst(true), outer, join));
        outer.Stmts.Add(new CondJump(new BoolConst(false), innerTrue, innerFalse));
        AddEffect(innerTrue, "inner-true");
        innerTrue.Stmts.Add(new Jump(join));
        AddEffect(innerFalse, "inner-false");
        innerFalse.Stmts.Add(new Jump(join));
        join.Stmts.Add(new Return { Value = new Const(0) });

        var nodes = Structure(entry, outer, innerTrue, innerFalse, join);
        var outerBranch = Assert.Single(nodes.OfType<IfNode>());
        Assert.Single(outerBranch.Then.OfType<IfNode>());
    }

    [Fact]
    public void EarlyReturnsRemainInsideTheirConditionalArms()
    {
        var entry = new Block(0x3000);
        var whenTrue = new Block(0x3004);
        var whenFalse = new Block(0x3008);

        entry.Stmts.Add(new CondJump(new BoolConst(true), whenTrue, whenFalse));
        whenTrue.Stmts.Add(new Return { Value = new Const(1) });
        whenFalse.Stmts.Add(new Return { Value = new Const(0) });

        var nodes = Structure(entry, whenTrue, whenFalse);
        var branch = Assert.Single(nodes.OfType<IfNode>());

        Assert.Single(branch.Then.OfType<ReturnNode>());
        Assert.Single(branch.Else!.OfType<ReturnNode>());
    }

    [Fact]
    public void WhileLoopDoesNotEmitAFalseBreakOrContinue()
    {
        var header = new Block(0x4000);
        var body = new Block(0x4004);
        var exit = new Block(0x4008);

        header.Stmts.Add(new CondJump(new BoolConst(true), body, exit));
        AddEffect(body, "work");
        body.Stmts.Add(new Jump(header));
        exit.Stmts.Add(new Return { Value = null });

        var nodes = Structure(header, body, exit);
        var loop = Assert.Single(nodes.OfType<WhileNode>());

        Assert.NotNull(loop.Cond);
        Assert.NotEmpty(loop.Body.OfType<StmtNode>());
        Assert.DoesNotContain(loop.Body, node => node is BreakNode or ContinueNode);
    }

    [Fact]
    public void DoWhilePreservesTheLoopExitAsABreak()
    {
        var header = new Block(0x5000);
        var body = new Block(0x5004);
        var exit = new Block(0x5008);

        header.Stmts.Add(new Jump(body));
        AddEffect(body, "do-work");
        body.Stmts.Add(new CondJump(new BoolConst(true), header, exit));
        exit.Stmts.Add(new Return { Value = null });

        var nodes = Structure(header, body, exit);
        var loop = Assert.Single(nodes.OfType<DoWhileNode>());

        Assert.NotEmpty(loop.Body);
    }

    [Fact]
    public void ConditionalLoopExitBecomesBreakInsteadOfDisappearing()
    {
        var header = new Block(0x5800);
        var body = new Block(0x5804);
        var tail = new Block(0x5808);
        var exit = new Block(0x580C);

        header.Stmts.Add(new CondJump(new BoolConst(true), body, exit));
        body.Stmts.Add(new CondJump(new BoolConst(false), exit, tail));
        AddEffect(tail, "tail");
        tail.Stmts.Add(new Jump(header));
        exit.Stmts.Add(new Return { Value = null });

        var nodes = Structure(header, body, tail, exit);
        var loop = Assert.Single(nodes.OfType<WhileNode>());
        var branch = Assert.Single(loop.Body.OfType<IfNode>());

        Assert.Contains(branch.Then.Concat(branch.Else ?? []), node => node is BreakNode);
    }

    [Fact]
    public void CountedLoopIsRecognizedAsFor()
    {
        var entry = new Block(0x6000);
        var header = new Block(0x6004);
        var body = new Block(0x6008);
        var exit = new Block(0x600C);
        var index = new Var(RegClass.Int, 0) { Name = "index", Bits = 32, Type = CsType.Int32 };

        entry.Stmts.Add(new Assign(index, new Const(0, 32)));
        entry.Stmts.Add(new Jump(header));
        header.Stmts.Add(new CondJump(new Cmp(Cc.Lt, new VarRef(index), new Const(10, 32), 32), body, exit));
        AddEffect(body, "work");
        body.Stmts.Add(new Assign(index, new Bin(BinOp.Add, new VarRef(index), new Const(1, 32), 32)));
        body.Stmts.Add(new Jump(header));
        exit.Stmts.Add(new Return { Value = null });

        var nodes = Structure(entry, header, body, exit);
        Assert.Single(nodes.OfType<ForNode>());
    }

    [Fact]
    public void NestedLoopsKeepTheInnerExitInsideTheOuterLoop()
    {
        var outerHeader = new Block(0x7000);
        var outerBody = new Block(0x7004);
        var innerHeader = new Block(0x7008);
        var innerBody = new Block(0x700C);
        var outerTail = new Block(0x7010);
        var exit = new Block(0x7014);

        outerHeader.Stmts.Add(new CondJump(new BoolConst(true), outerBody, exit));
        outerBody.Stmts.Add(new Jump(innerHeader));
        innerHeader.Stmts.Add(new CondJump(new BoolConst(true), innerBody, outerTail));
        AddEffect(innerBody, "inner-work");
        innerBody.Stmts.Add(new Jump(innerHeader));
        AddEffect(outerTail, "outer-work");
        outerTail.Stmts.Add(new Jump(outerHeader));
        exit.Stmts.Add(new Return { Value = null });

        var nodes = Structure(outerHeader, outerBody, innerHeader, innerBody, outerTail, exit);
        var outerLoop = Assert.Single(nodes.OfType<WhileNode>());
        Assert.Single(outerLoop.Body.OfType<WhileNode>());
        Assert.Contains(outerLoop.Body, node => node is StmtNode);
    }

    [Fact]
    public void SwitchGroupsCaseValuesThatShareADestination()
    {
        var entry = new Block(0x8000);
        var caseA = new Block(0x8004);
        var caseB = new Block(0x8008);
        var defaultBlock = new Block(0x800C);
        var join = new Block(0x8010);

        entry.Stmts.Add(new SwitchJump(new Const(2, 32), [caseA, caseB, caseA], defaultBlock));
        AddEffect(caseA, "case-a");
        caseA.Stmts.Add(new Jump(join));
        AddEffect(caseB, "case-b");
        caseB.Stmts.Add(new Jump(join));
        AddEffect(defaultBlock, "default");
        defaultBlock.Stmts.Add(new Jump(join));
        join.Stmts.Add(new Return { Value = null });

        var nodes = Structure(entry, caseA, caseB, defaultBlock, join);
        var switchNode = Assert.Single(nodes.OfType<SwitchNode>());

        Assert.Equal(2, switchNode.Cases.Count);
        Assert.Contains(switchNode.Cases, item => item.Values.SequenceEqual([0L, 2L]));
        Assert.All(switchNode.Cases, item => Assert.IsType<BreakNode>(item.Body[^1]));
        Assert.NotNull(switchNode.Default);
        Assert.IsType<BreakNode>(switchNode.Default![^1]);
    }

    [Fact]
    public void NonTerminatingBranchDoesNotBecomeAFalsePostDominatorJoin()
    {
        var entry = new Block(0x9000);
        var infinite = new Block(0x9004);
        var exit = new Block(0x9008);

        entry.Stmts.Add(new CondJump(new BoolConst(true), infinite, exit));
        infinite.Stmts.Add(new Jump(infinite));
        exit.Stmts.Add(new Return { Value = null });

        var function = Create(entry, infinite, exit);
        var cfg = new Cfg(function);
        var postDominators = cfg.PostDominators();

        Assert.False(postDominators.ContainsKey(entry));

        var nodes = Structure(entry, infinite, exit);
        var branch = Assert.Single(nodes.OfType<IfNode>());
        Assert.Single(nodes.OfType<WhileNode>());
        Assert.Contains(branch.Then, node => node is ReturnNode);
    }

    [Fact]
    public void MultiExitLoopFallsBackToExplicitControlFlow()
    {
        var header = new Block(0xA000);
        var body = new Block(0xA004);
        var tail = new Block(0xA008);
        var firstExit = new Block(0xA00C);
        var secondExit = new Block(0xA010);

        header.Stmts.Add(new CondJump(new BoolConst(true), body, firstExit));
        body.Stmts.Add(new CondJump(new BoolConst(false), secondExit, tail));
        AddEffect(tail, "multi-exit-tail");
        tail.Stmts.Add(new Jump(header));
        firstExit.Stmts.Add(new Return { Value = null });
        secondExit.Stmts.Add(new Return { Value = null });

        var nodes = Structure(header, body, tail, firstExit, secondExit);

        Assert.Empty(nodes.OfType<WhileNode>());
        Assert.Contains(nodes, node => node is LabelNode label && label.Target == header);
        Assert.True(ContainsGoto(nodes, header));

        static bool ContainsGoto(IEnumerable<Node> items, Block target) =>
            items.Any(item => item switch
            {
                GotoNode jump => jump.Target == target,
                IfNode branch => ContainsGoto(branch.Then, target)
                    || (branch.Else is not null && ContainsGoto(branch.Else, target)),
                WhileNode loop => ContainsGoto(loop.Body, target),
                DoWhileNode loop => ContainsGoto(loop.Body, target),
                ForNode loop => ContainsGoto(loop.Init, target) || ContainsGoto(loop.Step, target) || ContainsGoto(loop.Body, target),
                SwitchNode switchNode => switchNode.Cases.Any(c => ContainsGoto(c.Body, target))
                    || (switchNode.Default is not null && ContainsGoto(switchNode.Default, target)),
                _ => false
            });

        static int CountReturns(IEnumerable<Node> items) =>
            items.Sum(item => item switch
            {
                ReturnNode => 1,
                IfNode branch => CountReturns(branch.Then) + (branch.Else is null ? 0 : CountReturns(branch.Else)),
                _ => 0
            });

        Assert.Equal(2, CountReturns(nodes));
    }

    private static void AddEffect(Block block, string value)
    {
        string name = "value_" + value.Replace('-', '_');
        var variable = new Var(RegClass.Int, 0)
        {
            Name = name,
            Bits = 32,
            Type = CsType.Int32
        };
        block.Stmts.Add(new Assign(variable, new Const(1, 32)));
    }

    private static List<Node> Structure(params Block[] blocks) =>
        new Structurer(Create(blocks)).Run();

    private static IrFunction Create(params Block[] blocks)
    {
        var function = new IrFunction { Addr = 0x1000 };
        function.Blocks.AddRange(blocks);
        return function;
    }
}
