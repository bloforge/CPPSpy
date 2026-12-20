using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class SingleUseTempsTests
{
    private static readonly Var Owner = new(RegClass.Int, 19);

    private static CallExpr Call(int method, params Expr[] args) => new(new ManagedTarget(method), args.ToList());

    private static Node Set(Var variable, Expr value) => new StmtNode(new Assign(variable, value));

    private static Node Run(Expr value) => new StmtNode(new ExprStmt(value));

    private static void Fold(List<Node> body, bool reference = true) => SingleUseTemps.Fold(body, new IdiomLookup { IsReference = _ => reference });

    [Fact]
    public void CallResultMovesIntoCondition()
    {
        var flag = new Var(RegClass.Int, 0);
        var body = new List<Node> { Set(flag, Call(1, new VarRef(Owner))), new IfNode(new Cmp(Cc.Ne, new VarRef(flag), new Const(0)), new List<Node>(), null) };
        Fold(body);
        var check = Assert.IsType<IfNode>(Assert.Single(body));
        Assert.Equal(new Cmp(Cc.Ne, Call(1, new VarRef(Owner)), new Const(0)), check.Cond);
    }

    [Fact]
    public void ChainedTemporariesCollapseIntoOneCall()
    {
        var text = new Var(RegClass.Int, 0);
        var joined = new Var(RegClass.Int, 1);
        var body = new List<Node>
        {
            Set(text, new FieldAccess(new VarRef(Owner), 4, 8)),
            Set(joined, Call(2, new StringLit("a"), new VarRef(text))),
            Run(Call(3, new VarRef(joined))),
        };
        Fold(body);
        var statement = Assert.IsType<ExprStmt>(Assert.IsType<StmtNode>(Assert.Single(body)).Stmt);
        Assert.Equal(Call(3, Call(2, new StringLit("a"), new FieldAccess(new VarRef(Owner), 4, 8))), statement.Value);
    }

    [Fact]
    public void TemporaryUsedTwiceStays()
    {
        var value = new Var(RegClass.Int, 0);
        var body = new List<Node> { Set(value, Call(1)), Run(Call(2, new VarRef(value))), Run(Call(3, new VarRef(value))) };
        Fold(body);
        Assert.Equal(3, body.Count);
    }

    [Fact]
    public void CallIsNotMovedPastAnEarlierCall()
    {
        var value = new Var(RegClass.Int, 0);
        var body = new List<Node> { Set(value, Call(1)), Run(Call(2, Call(4), new VarRef(value))) };
        Fold(body);
        Assert.Equal(2, body.Count);
    }

    [Fact]
    public void CallIsNotMovedPastAnEarlierFieldRead()
    {
        var value = new Var(RegClass.Int, 0);
        var body = new List<Node> { Set(value, Call(1)), Run(Call(2, new FieldAccess(new VarRef(Owner), 4, 8), new VarRef(value))) };
        Fold(body);
        Assert.Equal(2, body.Count);
    }

    [Fact]
    public void CallIsNotMovedIntoAShortCircuitOperand()
    {
        var value = new Var(RegClass.Int, 0);
        var body = new List<Node> { Set(value, Call(1)), new IfNode(new BoolAnd(new VarRef(Owner), new VarRef(value)), new List<Node>(), null) };
        Fold(body);
        Assert.Equal(2, body.Count);
    }

    [Fact]
    public void TemporaryUsedLaterIsNotMovedAcrossStatements()
    {
        var value = new Var(RegClass.Int, 0);
        var body = new List<Node> { Set(value, Call(1)), Run(Call(2)), Run(Call(3, new VarRef(value))) };
        Fold(body);
        Assert.Equal(3, body.Count);
    }

    [Fact]
    public void ReceiverOfAStoreMovesOnlyForReferenceTypes()
    {
        var holder = new Var(RegClass.Int, 0);
        List<Node> Build() => new()
        {
            Set(holder, new FieldAccess(new VarRef(Owner), 5, 8)),
            new StmtNode(new StoreStmt(new FieldAccess(new VarRef(holder), 6, 4), Call(7), 4) { IsLValue = true }),
        };
        var reference = Build();
        Fold(reference, reference: true);
        var store = Assert.IsType<StoreStmt>(Assert.IsType<StmtNode>(Assert.Single(reference)).Stmt);
        Assert.Equal(new FieldAccess(new FieldAccess(new VarRef(Owner), 5, 8), 6, 4), store.Address);
        var structure = Build();
        Fold(structure, reference: false);
        Assert.Equal(2, structure.Count);
    }

    [Fact]
    public void RawValuesStay()
    {
        var value = new Var(RegClass.Int, 0);
        var body = new List<Node> { Set(value, new Load(new VarRef(Owner), 8)), Run(Call(2, new VarRef(value))) };
        Fold(body);
        Assert.Equal(2, body.Count);
    }

    [Fact]
    public void AddressTakenTemporaryStays()
    {
        var value = new Var(RegClass.Int, 0);
        var body = new List<Node> { Set(value, Call(1)), Run(Call(2, new AddrOf(new VarRef(value)))) };
        Fold(body);
        Assert.Equal(2, body.Count);
    }
}
