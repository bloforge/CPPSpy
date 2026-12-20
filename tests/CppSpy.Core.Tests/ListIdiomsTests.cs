using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class ListIdiomsTests
{
    private const int Items = 1, Size = 2, Version = 3, Grow = 50, Add = 51, Clear = 52, ArrayClear = 53;

    private static readonly IdiomLookup Lookup = new()
    {
        ListField = field => field switch { Items => "_items", Size => "_size", Version => "_version", _ => null },
        ListMethod = call => call.Target is ManagedTarget { MethodIndex: Grow } ? "AddWithResize" : null,
        ListCall = (_, name, args) => name switch { "Add" => new CallExpr(new ManagedTarget(Add), args), "Clear" => new CallExpr(new ManagedTarget(Clear), args), _ => null },
        IsArrayClear = call => call.Target is ManagedTarget { MethodIndex: ArrayClear },
    };

    private sealed class Shape
    {
        public Var List { get; } = new(RegClass.Int, 19);
        public Var ItemsVar { get; } = new(RegClass.Int, 8);
        public Var SizeVar { get; } = new(RegClass.Int, 10);
        public Var Junk { get; } = new(RegClass.Int, 2);
        public Var Lookup { get; } = new(RegClass.Int, 3);
        public Expr Owner => new VarRef(List);

        public List<Node> Build(Expr item, Expr? slowItem = null, List<Node>? between = null, List<Node>? after = null)
        {
            var fast = new List<Node>
            {
                Store(new FieldAccess(Owner, Size, 4), new Bin(BinOp.Add, new VarRef(SizeVar), new Const(1))),
                Store(new ArrayElem(new VarRef(ItemsVar), new VarRef(SizeVar), 8), item),
                new StmtNode(new Assign(Junk, new Const(0))),
            };
            var slow = new List<Node>
            {
                new StmtNode(new Assign(Lookup, new Load(new Bin(BinOp.Add, new MethodSpecOf(5), new Const(32)), 8))),
                new StmtNode(new ExprStmt(new CallExpr(new ManagedTarget(Grow), new List<Expr> { Owner, slowItem ?? item }))),
                new StmtNode(new Assign(Junk, new VarRef(Lookup))),
            };
            var body = new List<Node> { new StmtNode(new Assign(ItemsVar, new FieldAccess(Owner, Items, 8))) };
            body.AddRange(between ?? new List<Node>());
            body.Add(Store(new FieldAccess(Owner, Version, 4), new Bin(BinOp.Add, new FieldAccess(Owner, Version, 4), new Const(1), 32)));
            body.Add(new StmtNode(new Assign(SizeVar, new FieldAccess(Owner, Size, 4))));
            body.Add(new IfNode(new Cmp(Cc.Lo, new Trunc(new VarRef(SizeVar), 32), new ArrayLength(new VarRef(ItemsVar)), 32), fast, slow));
            body.AddRange(after ?? new List<Node> { new ReturnNode(null) });
            return body;
        }
    }

    private static Node Store(Expr address, Expr value) => new StmtNode(new StoreStmt(address, value, 8) { IsLValue = true });

    [Fact]
    public void InlinedAddBecomesAddCall()
    {
        var shape = new Shape();
        var body = shape.Build(new StringLit("x"));
        ListIdioms.Fold(body, Lookup);
        Assert.Equal(2, body.Count);
        var call = Assert.IsType<CallExpr>(Assert.IsType<ExprStmt>(Assert.IsType<StmtNode>(body[0]).Stmt).Value);
        Assert.Equal(new CallExpr(new ManagedTarget(Add), new List<Expr> { shape.Owner, new StringLit("x") }), call);
    }

    [Fact]
    public void StatementsBetweenAreKeptBeforeTheCall()
    {
        var shape = new Shape();
        var item = new Var(RegClass.Int, 1);
        var read = new StmtNode(new Assign(item, new FieldAccess(new VarRef(new Var(RegClass.Int, 27)), 9, 8)));
        var body = shape.Build(new VarRef(item), between: new List<Node> { read });
        ListIdioms.Fold(body, Lookup);
        Assert.Equal(3, body.Count);
        Assert.Same(read, body[0]);
        Assert.IsType<ExprStmt>(Assert.IsType<StmtNode>(body[1]).Stmt);
    }

    [Fact]
    public void JunkValueUsedLaterBlocksTheFold()
    {
        var shape = new Shape();
        var after = new List<Node> { new StmtNode(new ExprStmt(new CallExpr(new ManagedTarget(9), new List<Expr> { new VarRef(shape.Junk) }))) };
        var body = shape.Build(new StringLit("x"), after: after);
        ListIdioms.Fold(body, Lookup);
        Assert.Equal(5, body.Count);
    }

    [Fact]
    public void JunkCopiedIntoADeadVariableIsRemoved()
    {
        var shape = new Shape();
        var copy = new Var(RegClass.Int, 4);
        var after = new List<Node> { new StmtNode(new Assign(copy, new VarRef(shape.Junk))), new ReturnNode(null) };
        var body = shape.Build(new StringLit("x"), after: after);
        ListIdioms.Fold(body, Lookup);
        Assert.Equal(2, body.Count);
        Assert.IsType<ReturnNode>(body[1]);
    }

    [Fact]
    public void DifferentItemsInTheTwoPathsBlockTheFold()
    {
        var shape = new Shape();
        var body = shape.Build(new StringLit("x"), slowItem: new StringLit("y"));
        ListIdioms.Fold(body, Lookup);
        Assert.Equal(5, body.Count);
    }

    [Fact]
    public void ItemsArrayUsedLaterBlocksTheFold()
    {
        var shape = new Shape();
        var after = new List<Node> { new ReturnNode(new VarRef(shape.ItemsVar)) };
        var body = shape.Build(new StringLit("x"), after: after);
        ListIdioms.Fold(body, Lookup);
        Assert.Equal(5, body.Count);
    }

    [Fact]
    public void FoldInsideNestedBlocks()
    {
        var shape = new Shape();
        var inner = shape.Build(new StringLit("x"));
        var body = new List<Node> { new WhileNode(null, inner) };
        ListIdioms.Fold(body, Lookup);
        Assert.Equal(2, inner.Count);
    }

    private static List<Node> ClearShape(Var list, Var size, Var bumped, Node? after = null)
    {
        Expr owner = new VarRef(list);
        var clear = new CallExpr(new ManagedTarget(ArrayClear), new List<Expr> { new FieldAccess(owner, Items, 8), new Const(0), new VarRef(size) });
        return new List<Node>
        {
            new StmtNode(new Assign(size, new FieldAccess(owner, Size, 4))),
            new StmtNode(new Assign(bumped, new Bin(BinOp.Add, new FieldAccess(owner, Version, 4), new Const(1), 32))),
            Store(new FieldAccess(owner, Size, 4), new Const(0, 32)),
            Store(new FieldAccess(owner, Version, 4), new VarRef(bumped)),
            new IfNode(new Cmp(Cc.Hs, new VarRef(size), new Const(1)), new List<Node> { new StmtNode(new ExprStmt(clear)) }, null),
            after ?? new ReturnNode(null),
        };
    }

    [Fact]
    public void InlinedClearBecomesClearCall()
    {
        var list = new Var(RegClass.Int, 19);
        var body = ClearShape(list, new Var(RegClass.Int, 8), new Var(RegClass.Int, 9));
        ListIdioms.Fold(body, Lookup);
        Assert.Equal(2, body.Count);
        var call = Assert.IsType<CallExpr>(Assert.IsType<ExprStmt>(Assert.IsType<StmtNode>(body[0]).Stmt).Value);
        Assert.Equal(new CallExpr(new ManagedTarget(Clear), new List<Expr> { new VarRef(list) }), call);
    }

    [Fact]
    public void ClearWithoutArrayClearBecomesClearCall()
    {
        var list = new Var(RegClass.Int, 19);
        Expr owner = new VarRef(list);
        var body = new List<Node>
        {
            Store(new FieldAccess(owner, Version, 4), new Bin(BinOp.Add, new FieldAccess(owner, Version, 4), new Const(1), 32)),
            Store(new FieldAccess(owner, Size, 4), new Const(0, 32)),
        };
        ListIdioms.Fold(body, Lookup);
        Assert.IsType<ExprStmt>(Assert.IsType<StmtNode>(Assert.Single(body)).Stmt);
    }

    [Fact]
    public void ClearWhoseOldSizeIsUsedLaterIsLeftAlone()
    {
        var size = new Var(RegClass.Int, 8);
        var body = ClearShape(new Var(RegClass.Int, 19), size, new Var(RegClass.Int, 9), new ReturnNode(new VarRef(size)));
        ListIdioms.Fold(body, Lookup);
        Assert.Equal(6, body.Count);
    }
}

