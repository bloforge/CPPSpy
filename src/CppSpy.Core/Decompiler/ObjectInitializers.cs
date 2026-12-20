namespace CppSpy.Core.Decompiler;

internal static class ObjectInitializers
{
    public static void Fold(List<Node> body, IdiomLookup lookup)
    {
        var counts = NodeTree.Count(body);
        foreach (var list in NodeTree.Lists(body))
            for (int i = list.Count - 2; i >= 0; i--)
                FoldAt(list, i, counts, lookup);
    }

    private static void FoldAt(List<Node> list, int i, NodeTree.Counts counts, IdiomLookup lookup)
    {
        if (list[i] is not StmtNode { Stmt: Assign { Value: NewWithCtor created } assign }) return;
        var target = assign.Dst;
        if (counts.DefsOf(target) != 1 || target.Name == "this" || !lookup.IsReference(target) || !lookup.IsMovable(target)) return;
        var members = new List<InitMember>();
        int at = i + 1;
        while (at < list.Count && Member(list[at], target, lookup) is { } member)
        {
            members.Add(member);
            at++;
        }
        if (members.Count == 0 || at >= list.Count || counts.UsesOf(target) != members.Count + 1) return;
        var init = new ObjectInit(created, members);
        if (SingleUseTemps.Inline(list[at], target, init, lookup.IsReference) is not { } replaced) return;
        list[at] = replaced;
        list.RemoveRange(i, at - i);
    }

    private static InitMember? Member(Node node, Var target, IdiomLookup lookup)
    {
        switch (node)
        {
            case StmtNode { Stmt: StoreStmt { IsLValue: true, Address: FieldAccess { Object: VarRef { Var: var owner } } field, Value: var value } } when owner == target && !NodeTree.Mentions(value, target):
                return new InitMember(field.FieldIndex, -1, value);
            case StmtNode { Stmt: ExprStmt { Value: CallExpr { Target: ManagedTarget or VirtualTarget, Args: [VarRef { Var: var owner }, var value] } setter } } when owner == target && !NodeTree.Mentions(value, target) && lookup.IsSetter(setter):
                return new InitMember(-1, setter.Target is ManagedTarget managed ? managed.MethodIndex : ((VirtualTarget)setter.Target).MethodIndex, value);
            default:
                return null;
        }
    }
}
