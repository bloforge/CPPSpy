namespace CppSpy.Core.Decompiler;

internal static class ListIdioms
{
    public static void Fold(List<Node> body, IdiomLookup lookup)
    {
        bool changed = true;
        for (int round = 0; changed && round < 64; round++)
        {
            changed = false;
            foreach (var list in NodeTree.Lists(body))
                for (int i = 0; i < list.Count; i++)
                    if (FoldAdd(body, list, i, lookup) || FoldClear(body, list, i, lookup)) changed = true;
        }
    }

    private static bool FoldAdd(List<Node> body, List<Node> list, int start, IdiomLookup lookup)
    {
        if (list[start] is not StmtNode { Stmt: Assign { Value: FieldAccess { Object: var owner } itemsRead } itemsAssign }) return false;
        if (lookup.ListField(itemsRead.FieldIndex) != "_items" || ExprUtil.HasCall(owner)) return false;
        var items = itemsAssign.Dst;
        var between = new List<Node>();
        var parts = new List<Node> { list[start] };
        Var? size = null;
        Var? version = null;
        bool bumped = false;
        int at = start + 1;
        for (; at < list.Count && list[at] is StmtNode { Stmt: var statement }; at++)
        {
            switch (statement)
            {
                case Assign { Value: FieldAccess sizeRead } sizeAssign when size is null && IsField(sizeRead, owner, "_size", lookup):
                    size = sizeAssign.Dst;
                    parts.Add(list[at]);
                    break;
                case Assign { Value: FieldAccess versionRead } versionAssign when version is null && !bumped && IsField(versionRead, owner, "_version", lookup):
                    version = versionAssign.Dst;
                    parts.Add(list[at]);
                    break;
                case StoreStmt { IsLValue: true, Address: FieldAccess versionField, Value: var bump } when !bumped && IsField(versionField, owner, "_version", lookup) && !ExprUtil.HasCall(bump):
                    bumped = true;
                    parts.Add(list[at]);
                    break;
                case Assign { Value: var value } other when !ExprUtil.HasCall(value) && !Mentions(value, items, size, version) && other.Dst != items:
                    between.Add(list[at]);
                    break;
                default:
                    return false;
            }
        }
        if (!bumped || size is null || at >= list.Count || list[at] is not IfNode { Else: not null } check) return false;
        parts.Add(check);
        var (fast, slow) = Branches(check, size, items);
        if (fast is null || slow is null) return false;
        var junk = new HashSet<Var>();
        var fastWork = WithoutJunk(fast, junk);
        var slowWork = WithoutJunk(slow, junk);
        if (fastWork is null || slowWork is null || FastAdd(fastWork, owner, size, items, lookup) is not { } added) return false;
        if (slowWork is not [StmtNode { Stmt: ExprStmt { Value: CallExpr { Args: [var slowOwner, var slowItem] } grow } }]
            || lookup.ListMethod(grow) != "AddWithResize" || !slowOwner.Equals(owner) || !slowItem.Equals(added)) return false;
        if (!UsedOnlyIn(body, items, parts) || !UsedOnlyIn(body, size, parts) || (version is not null && !UsedOnlyIn(body, version, parts))) return false;
        if (lookup.ListCall(itemsRead.FieldIndex, "Add", new List<Expr> { owner, added }) is not { } add) return false;
        var first = list[start];
        if (!JunkCleanup.RemoveDead(body, junk)) return false;
        int from = list.IndexOf(first);
        int to = list.IndexOf(check);
        var kept = list.GetRange(from, to - from).Where(between.Contains).ToList();
        kept.Add(new StmtNode(new ExprStmt(add) { Addr = itemsAssign.Addr }));
        list.RemoveRange(from, to + 1 - from);
        list.InsertRange(from, kept);
        return true;
    }

    private static bool FoldClear(List<Node> body, List<Node> list, int start, IdiomLookup lookup)
    {
        if (ClearPart(list[start], lookup) is not { } owner || ExprUtil.HasCall(owner.Object)) return false;
        if (start > 0 && ClearPart(list[start - 1], lookup) is { } earlier && earlier.Object.Equals(owner.Object)) return false;
        var parts = new List<Node>();
        Var? size = null;
        Var? version = null;
        bool emptied = false;
        bool bumped = false;
        int at = start;
        for (; at < list.Count && ClearPart(list[at], lookup) is { } part && part.Object.Equals(owner.Object); at++)
        {
            switch (((StmtNode)list[at]).Stmt)
            {
                case Assign { Value: FieldAccess } sizeAssign when size is null && lookup.ListField(part.FieldIndex) == "_size":
                    size = sizeAssign.Dst;
                    break;
                case Assign versionAssign when version is null && !bumped && lookup.ListField(part.FieldIndex) == "_version":
                    version = versionAssign.Dst;
                    break;
                case StoreStmt { Value: var zero } when !emptied && lookup.ListField(part.FieldIndex) == "_size" && StripWidth(zero) is Const { Value: 0 }:
                    emptied = true;
                    break;
                case StoreStmt { Value: var bump } when !bumped && lookup.ListField(part.FieldIndex) == "_version" && (version is not null && IsVar(bump, version) || IsIncrement(bump, part)):
                    bumped = true;
                    break;
                default:
                    return false;
            }
            parts.Add(list[at]);
        }
        if (!emptied || !bumped) return false;
        if (size is not null)
        {
            if (at >= list.Count || list[at] is not IfNode { Else: null or { Count: 0 }, Then: [StmtNode { Stmt: ExprStmt { Value: CallExpr { Args: [FieldAccess itemsRead, var from, var count] } clear } }] } check) return false;
            if (!IsNonEmpty(check.Cond, size) || !lookup.IsArrayClear(clear) || !itemsRead.Object.Equals(owner.Object) || lookup.ListField(itemsRead.FieldIndex) != "_items" || StripWidth(from) is not Const { Value: 0 } || !IsVar(count, size)) return false;
            parts.Add(check);
            at++;
        }
        if (!UsedOnlyIn(body, size, parts) || !UsedOnlyIn(body, version, parts)) return false;
        if (lookup.ListCall(owner.FieldIndex, "Clear", new List<Expr> { owner.Object }) is not { } call) return false;
        list.RemoveRange(start, at - start);
        list.Insert(start, new StmtNode(new ExprStmt(call) { Addr = ((StmtNode)parts[0]).Stmt.Addr }));
        return true;
    }

    private static FieldAccess? ClearPart(Node node, IdiomLookup lookup)
    {
        var access = node switch
        {
            StmtNode { Stmt: Assign { Value: FieldAccess read } } => read,
            StmtNode { Stmt: Assign { Value: var value } } => VersionPlusOne(value),
            StmtNode { Stmt: StoreStmt { IsLValue: true, Address: FieldAccess target } } => target,
            _ => null,
        };
        return access is not null && lookup.ListField(access.FieldIndex) is "_size" or "_version" ? access : null;
    }

    private static FieldAccess? VersionPlusOne(Expr value) => StripWidth(value) is Bin { Op: BinOp.Add, B: Const { Value: 1 } } add && StripWidth(add.A) is FieldAccess read ? read : null;

    private static bool IsIncrement(Expr value, FieldAccess field) => VersionPlusOne(value) is { } read && read.Equals(field);

    private static bool IsNonEmpty(Expr condition, Var size) => condition switch
    {
        Cmp { Cc: Cc.Ge or Cc.Hs, B: Const { Value: 1 } } atLeastOne => IsVar(atLeastOne.A, size),
        Cmp { Cc: Cc.Gt or Cc.Hi or Cc.Ne, B: Const { Value: 0 } } aboveZero => IsVar(aboveZero.A, size),
        _ => false,
    };

    private static Expr StripWidth(Expr expression)
    {
        while (expression is Trunc or Ext) expression = expression is Trunc truncate ? truncate.A : ((Ext)expression).A;
        return expression;
    }

    private static bool Mentions(Expr value, params Var?[] variables) => variables.Any(variable => variable is not null && NodeTree.Mentions(value, variable));

    private static bool IsField(FieldAccess access, Expr owner, string name, IdiomLookup lookup) => access.Object.Equals(owner) && lookup.ListField(access.FieldIndex) == name;

    private static (List<Node>? Fast, List<Node>? Slow) Branches(IfNode check, Var size, Var items) => check.Cond switch
    {
        Cmp { Cc: Cc.Lo, A: var left, B: ArrayLength { Array: VarRef { Var: var array } } } when IsVar(left, size) && array == items => (check.Then, check.Else),
        Cmp { Cc: Cc.Hs, A: var left, B: ArrayLength { Array: VarRef { Var: var array } } } when IsVar(left, size) && array == items => (check.Else, check.Then),
        _ => (null, null),
    };

    private static bool IsVar(Expr expression, Var variable)
    {
        while (expression is Trunc or Ext) expression = expression is Trunc truncate ? truncate.A : ((Ext)expression).A;
        return expression is VarRef { Var: var used } && used == variable;
    }

    private static List<Node>? WithoutJunk(List<Node> nodes, HashSet<Var> junk)
    {
        var work = new List<Node>();
        foreach (var node in nodes)
        {
            if (node is StmtNode { Stmt: Assign assign } && JunkCleanup.IsJunkValue(assign.Value)) { junk.Add(assign.Dst); continue; }
            if (node is not StmtNode) return null;
            work.Add(node);
        }
        return work;
    }

    private static Expr? FastAdd(List<Node> fast, Expr owner, Var size, Var items, IdiomLookup lookup)
    {
        if (fast.Count != 2) return null;
        Expr? added = null;
        bool grew = false;
        foreach (var node in fast)
        {
            switch (node)
            {
                case StmtNode { Stmt: StoreStmt { IsLValue: true, Address: FieldAccess sizeField, Value: var newSize } } when IsField(sizeField, owner, "_size", lookup) && NodeTree.Mentions(newSize, size) && !ExprUtil.HasCall(newSize):
                    grew = true;
                    break;
                case StmtNode { Stmt: StoreStmt { IsLValue: true, Address: ArrayElem { Array: VarRef { Var: var array }, Index: var index }, Value: var value } } when array == items && IsVar(index, size):
                    added = value;
                    break;
                default: return null;
            }
        }
        return grew ? added : null;
    }

    private static bool UsedOnlyIn(List<Node> body, Var? variable, List<Node> region)
    {
        if (variable is null) return true;
        var all = NodeTree.Count(body);
        var inside = NodeTree.Count(region);
        return all.UsesOf(variable) == inside.UsesOf(variable) && all.DefsOf(variable) == inside.DefsOf(variable);
    }
}
