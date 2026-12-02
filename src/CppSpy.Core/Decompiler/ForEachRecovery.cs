using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static class ForEachRecovery
{
    public static void Run(List<Node> nodes, LoweringContext context)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            switch (nodes[i])
            {
                case IfNode ifNode: Run(ifNode.Then, context); if (ifNode.Else is not null) Run(ifNode.Else, context); break;
                case WhileNode whileNode: Run(whileNode.Body, context); break;
                case DoWhileNode doWhileNode: Run(doWhileNode.Body, context); break;
                case ForNode forNode: Run(forNode.Body, context); break;
                case ForEachNode forEachNode: Run(forEachNode.Body, context); break;
                case SwitchNode switchNode: foreach (var switchCase in switchNode.Cases) Run(switchCase.Body, context); if (switchNode.Default is not null) Run(switchNode.Default, context); break;
                case TryNode tryNode:
                    Run(tryNode.Body, context);
                    Run(tryNode.Handler, context);
                    if (tryNode.Kind != HandlerKind.Cleanup || tryNode.Body.Where(n => n is not LabelNode).ToList() is not [WhileNode wrapped]) break;
                    nodes[i] = wrapped;
                    if (TryRecover(nodes, i, wrapped, context)) { i = -1; continue; }
                    nodes[i] = tryNode;
                    break;
            }
            if (nodes[i] is WhileNode loop && TryRecover(nodes, i, loop, context)) i = Math.Max(-1, i - 1);
        }
    }

    private static Expr PeelBool(Expr expression)
    {
        while (true)
        {
            switch (expression)
            {
                case Trunc truncation: expression = truncation.A; continue;
                case Ext extension: expression = extension.A; continue;
                case Bin { Op: BinOp.And, B: Const { Value: 1 } } binary: expression = binary.A; continue;
                case Cmp { Cc: Cc.Ne, B: Const { Value: 0 } } comparison: expression = comparison.A; continue;
                default: return expression;
            }
        }
    }

    private static Var? ReceiverVar(Expr expression) => expression switch
    {
        VarRef varRef => varRef.Var,
        AddrOf { Inner: VarRef innerRef } => innerRef.Var,
        _ => null,
    };

    private static string? MethodName(LoweringContext context, CallExpr callExpr) => callExpr.Target switch
    {
        ManagedTarget managedTarget => context.P.Methods[managedTarget.MethodIndex].Name,
        VirtualTarget virtualTarget => context.P.Methods[virtualTarget.MethodIndex].Name,
        _ => null,
    };

    private static bool TryRecover(List<Node> nodes, int loopIndex, WhileNode loop, LoweringContext context)
    {
        if (loop.Cond is null || PeelBool(loop.Cond) is not CallExpr { Args.Count: >= 1 } moveCall || MethodName(context, moveCall) != "MoveNext" || ReceiverVar(moveCall.Args[0]) is not { } enumerator) return false;
        if (loop.Body.Count == 0 || loop.Body[0] is not StmtNode { Stmt: Assign { Dst: var item, Value: var currentValue } }) return false;
        bool isCurrent = currentValue switch
        {
            CallExpr { Args.Count: >= 1 } currentCall when MethodName(context, currentCall) == "get_Current" && ReceiverVar(currentCall.Args[0]) == enumerator => true,
            FieldAccess { Object: var fieldObject } fieldAccess when ReceiverVar(fieldObject) == enumerator && IsCurrentField(context, fieldAccess.FieldIndex) => true,
            _ => false,
        };
        if (!isCurrent) return false;

        var aliases = new HashSet<Var> { enumerator };
        Expr? collection = null;
        var toRemove = new List<int>();
        for (int j = loopIndex - 1; j >= 0 && collection is null; j--)
        {
            if (nodes[j] is not StmtNode { Stmt: var statement }) break;
            switch (statement)
            {
                case Assign { Dst: var destination, Value: CallExpr { Args.Count: >= 1 } getEnumeratorCall } when aliases.Contains(destination) && MethodName(context, getEnumeratorCall) == "GetEnumerator":
                    collection = getEnumeratorCall.Args[0] is AddrOf addressOf ? addressOf.Inner : getEnumeratorCall.Args[0];
                    toRemove.Add(j);
                    break;
                case Assign { Dst: var aliasDestination, Value: VarRef source } when aliases.Contains(aliasDestination):
                    aliases.Add(source.Var);
                    toRemove.Add(j);
                    break;
                case StoreStmt { IsLValue: true, Address: VarRef destinationAddress, Value: VarRef sourceValue } when aliases.Contains(destinationAddress.Var):
                    aliases.Add(sourceValue.Var);
                    toRemove.Add(j);
                    break;
                default:
                    if (StatementMentions(statement, aliases)) return false;
                    break;
            }
        }
        if (collection is null) return false;

        int after = loopIndex + 1;
        if (after < nodes.Count && IsDispose(nodes[after], context, aliases)) toRemove.Add(after);
        else if (after < nodes.Count && nodes[after] is IfNode { Else: null or { Count: 0 }, Then: [var onlyNode] } && IsDispose(onlyNode, context, aliases)) toRemove.Add(after);

        var body = loop.Body.Skip(1).ToList();
        StripDisposeCalls(body, context, aliases);
        foreach (int nodeIndex in toRemove.OrderByDescending(x => x)) nodes.RemoveAt(nodeIndex);
        int position = nodes.IndexOf(loop);
        nodes[position] = new ForEachNode(item, collection, body);
        return true;
    }

    private static void StripDisposeCalls(List<Node> nodes, LoweringContext context, HashSet<Var> aliases)
    {
        for (int i = nodes.Count - 1; i >= 0; i--)
        {
            switch (nodes[i])
            {
                case var node when IsDispose(node, context, aliases): nodes.RemoveAt(i); break;
                case IfNode { Else: null or { Count: 0 }, Then: [var onlyNode] } when IsDispose(onlyNode, context, aliases): nodes.RemoveAt(i); break;
                case IfNode ifNode: StripDisposeCalls(ifNode.Then, context, aliases); if (ifNode.Else is not null) StripDisposeCalls(ifNode.Else, context, aliases); break;
                case WhileNode whileNode: StripDisposeCalls(whileNode.Body, context, aliases); break;
                case DoWhileNode doWhileNode: StripDisposeCalls(doWhileNode.Body, context, aliases); break;
                case ForNode forNode: StripDisposeCalls(forNode.Body, context, aliases); break;
                case ForEachNode forEachNode: StripDisposeCalls(forEachNode.Body, context, aliases); break;
                case SwitchNode switchNode: foreach (var switchCase in switchNode.Cases) StripDisposeCalls(switchCase.Body, context, aliases); if (switchNode.Default is not null) StripDisposeCalls(switchNode.Default, context, aliases); break;
                case TryNode tryNode: StripDisposeCalls(tryNode.Body, context, aliases); break;
            }
        }
    }

    private static bool IsCurrentField(LoweringContext context, int fieldIndex)
    {
        if (fieldIndex < 0 || fieldIndex >= context.P.Meta.Fields.Length) return false;
        string fieldName = context.P.Meta.GetString(context.P.Meta.Fields[fieldIndex].NameIndex);
        return fieldName is "_current" or "current" or "m_Current" or "Current" or "curr";
    }

    private static bool IsDispose(Node node, LoweringContext context, HashSet<Var> aliases) =>
        node is StmtNode { Stmt: ExprStmt { Value: CallExpr { Args.Count: >= 1 } call } } && MethodName(context, call) == "Dispose" && ReceiverVar(call.Args[0]) is { } receiver && aliases.Contains(receiver);

    private static bool StatementMentions(Stmt statement, HashSet<Var> vars)
    {
        bool found = false;
        foreach (var operand in statement.Operands()) ExprUtil.Visit(operand, node => { if (node is VarRef varRef && vars.Contains(varRef.Var)) found = true; });
        return found;
    }
}
