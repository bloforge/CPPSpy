namespace CppSpy.Core.Decompiler;

internal static class SingleUseTemps
{
    public static void Fold(List<Node> body, IdiomLookup lookup)
    {
        var counts = NodeTree.Count(body);
        foreach (var list in NodeTree.Lists(body)) FoldList(list, counts, lookup);
    }

    private static void FoldList(List<Node> list, NodeTree.Counts counts, IdiomLookup lookup)
    {
        for (int i = list.Count - 2; i >= 0; i--)
        {
            if (list[i] is not StmtNode { Stmt: Assign assign }) continue;
            var variable = assign.Dst;
            if (variable.Name == "this" || counts.DefsOf(variable) != 1 || counts.UsesOf(variable) != 1 || !Movable(assign.Value) || !lookup.IsMovable(variable)) continue;
            if (Inline(list[i + 1], variable, assign.Value, lookup.IsReference) is not { } replaced) continue;
            list[i + 1] = replaced;
            list.RemoveAt(i);
        }
    }

    private static bool Movable(Expr value) => value switch
    {
        CallExpr { Target: ManagedTarget or VirtualTarget } => !HasRaw(value),
        FieldAccess or StaticFieldAccess or ArrayElem or ArrayLength or StringLength or StringChar => !HasRaw(value),
        NewWithCtor or NewValue or NewArray or StringLit or IsInstOf or BoxOf or ObjectInit => !HasRaw(value),
        _ => false,
    };

    private static bool HasRaw(Expr value)
    {
        bool found = false;
        ExprUtil.Visit(value, node => { if (node is Load or StackAddr or AddrOf or Undef or Intrinsic or CallExpr { Target: DirectTarget or IndirectTarget or NativeTarget }) found = true; });
        return found;
    }

    internal static Node? Inline(Node next, Var variable, Expr value, Func<Var, bool> isReference)
    {
        var scan = new Scan(variable);
        switch (next)
        {
            case StmtNode { Stmt: Assign assign }:
                scan.Walk(assign.Value, false);
                break;
            case StmtNode { Stmt: ExprStmt exprStmt }:
                scan.Walk(exprStmt.Value, false);
                break;
            case StmtNode { Stmt: StoreStmt { IsLValue: true } store }:
                if (!ScanTarget(scan, store.Address, variable, isReference)) return null;
                scan.Walk(store.Value, false);
                break;
            case IfNode ifNode: scan.Walk(ifNode.Cond, false); break;
            case SwitchNode switchNode: scan.Walk(switchNode.Value, false); break;
            case ReturnNode { Value: { } returned }: scan.Walk(returned, false); break;
            case ThrowNode throwNode: scan.Walk(throwNode.Value, false); break;
            case ForEachNode forEachNode: scan.Walk(forEachNode.Collection, false); break;
            default: return null;
        }
        if (!scan.Found || scan.Blocked) return null;
        if (ExprUtil.HasCall(value) && (scan.PriorCall || scan.PriorRead)) return null;
        if (ExprUtil.ReadsMemory(value) && scan.PriorCall) return null;
        return Replace(next, variable, value);
    }

    private static bool ScanTarget(Scan scan, Expr address, Var variable, Func<Var, bool> isReference)
    {
        switch (address)
        {
            case FieldAccess { Object: VarRef { Var: var receiver } } when receiver == variable:
                if (!isReference(variable)) return false;
                scan.Found = true;
                return true;
            case FieldAccess fieldAccess: scan.Walk(fieldAccess.Object, false); return true;
            case StaticFieldAccess: return true;
            case ArrayElem arrayElem: scan.Walk(arrayElem.Array, false); scan.Walk(arrayElem.Index, false); return true;
            default: return !NodeTree.Mentions(address, variable);
        }
    }

    private static Node? Replace(Node next, Var variable, Expr value)
    {
        Expr Swap(Expr expression) => NodeTree.Substitute(expression, variable, value);
        switch (next)
        {
            case StmtNode stmtNode: return NodeTree.Map(stmtNode.Stmt, Swap) is { } mapped ? new StmtNode(mapped) : null;
            case IfNode ifNode: ifNode.Cond = Swap(ifNode.Cond); return ifNode;
            case SwitchNode switchNode: switchNode.Value = Swap(switchNode.Value); return switchNode;
            case ReturnNode returnNode: returnNode.Value = Swap(returnNode.Value!); return returnNode;
            case ThrowNode throwNode: throwNode.Value = Swap(throwNode.Value); return throwNode;
            case ForEachNode forEachNode: forEachNode.Collection = Swap(forEachNode.Collection); return forEachNode;
            default: return null;
        }
    }

    private sealed class Scan(Var variable)
    {
        public bool Found { get; set; }
        public bool Blocked { get; private set; }
        public bool PriorCall { get; private set; }
        public bool PriorRead { get; private set; }

        public void Walk(Expr expression, bool conditional)
        {
            if (Found) return;
            if (expression is VarRef { Var: var used } && used == variable)
            {
                Found = true;
                Blocked = conditional;
                return;
            }
            if (!NodeTree.Mentions(expression, variable))
            {
                if (ExprUtil.HasCall(expression)) PriorCall = true;
                if (ExprUtil.ReadsMemory(expression)) PriorRead = true;
                return;
            }
            if (expression is AddrOf or Load or StackAddr)
            {
                Found = true;
                Blocked = true;
                return;
            }
            int index = 0;
            foreach (var child in ExprUtil.Children(expression))
            {
                Walk(child, conditional || ConditionalChild(expression, index));
                if (Found) return;
                index++;
            }
        }

        private static bool ConditionalChild(Expr parent, int index) => parent switch
        {
            Select or FlagsSelect => index > 0,
            BoolAnd or BoolOr => index > 0,
            _ => false,
        };
    }
}
