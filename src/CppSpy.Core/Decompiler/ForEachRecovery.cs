using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static class ForEachRecovery
{
    public static void Run(List<Node> nodes, LoweringContext context) => Run(nodes, nodes, context);

    private static void Run(List<Node> nodes, List<Node> root, LoweringContext context)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            switch (nodes[i])
            {
                case IfNode ifNode: Run(ifNode.Then, root, context); if (ifNode.Else is not null) Run(ifNode.Else, root, context); break;
                case WhileNode whileNode: Run(whileNode.Body, root, context); break;
                case DoWhileNode doWhileNode: Run(doWhileNode.Body, root, context); break;
                case ForNode forNode: Run(forNode.Body, root, context); break;
                case ForEachNode forEachNode: Run(forEachNode.Body, root, context); break;
                case SwitchNode switchNode: foreach (var switchCase in switchNode.Cases) Run(switchCase.Body, root, context); if (switchNode.Default is not null) Run(switchNode.Default, root, context); break;
                case TryNode tryNode:
                    Run(tryNode.Body, root, context);
                    Run(tryNode.Handler, root, context);
                    if (tryNode.Kind != HandlerKind.Cleanup || tryNode.Body is not [WhileNode wrapped]) break;
                    nodes[i] = wrapped;
                    if (TryRecover(nodes, i, wrapped, tryNode.Handler, root, context)) { i = -1; continue; }
                    nodes[i] = tryNode;
                    break;
            }
            if (nodes[i] is WhileNode loop && TryRecover(nodes, i, loop, null, root, context)) i = Math.Max(-1, i - 1);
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

    private static Expr? Negated(Expr expression) => expression switch
    {
        BoolNot negation => PeelBool(negation.A),
        Cmp { Cc: Cc.Eq, B: Const { Value: 0 } } comparison => PeelBool(comparison.A),
        _ => null,
    };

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

    private static bool IsMoveNext(Expr expression, LoweringContext context) =>
        expression is CallExpr { Args.Count: >= 1 } call && MethodName(context, call) == "MoveNext";

    private static (CallExpr MoveNext, int Start)? LoopHead(WhileNode loop, List<Node> root, LoweringContext context)
    {
        if (loop.Cond is not null) return IsMoveNext(PeelBool(loop.Cond), context) ? ((CallExpr)PeelBool(loop.Cond), 0) : null;
        if (loop.Body is [IfNode { Then: [BreakNode], Else: null or { Count: 0 } } exit, ..] && Negated(exit.Cond) is { } direct && IsMoveNext(direct, context)) return ((CallExpr)direct, 1);
        if (loop.Body is not [StmtNode { Stmt: Assign { Dst: var moved, Value: var value } }, IfNode { Then: [BreakNode], Else: null or { Count: 0 } } test, ..]) return null;
        if (!IsMoveNext(value, context) || Negated(test.Cond) is not VarRef { Var: var tested } || tested != moved || CountMentions(root, moved) != 1) return null;
        return ((CallExpr)value, 2);
    }

    private static bool TryRecover(List<Node> nodes, int loopIndex, WhileNode loop, List<Node>? handler, List<Node> root, LoweringContext context)
    {
        if (LoopHead(loop, root, context) is not var (moveCall, start) || ReceiverVar(moveCall.Args[0]) is not { } enumerator) return false;
        Var? item = null;
        if (loop.Body.Count > start && loop.Body[start] is StmtNode { Stmt: Assign { Dst: var assigned, Value: var currentValue } } && IsCurrentRead(context, currentValue, new HashSet<Var> { enumerator }))
        {
            item = assigned;
            start++;
        }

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
        if (handler is not null && !OnlyDisposes(handler, context, aliases)) return false;

        int after = loopIndex + 1;
        if (after < nodes.Count && IsDispose(nodes[after], context, aliases)) toRemove.Add(after);
        else if (after < nodes.Count && nodes[after] is IfNode { Else: null or { Count: 0 }, Then: [var onlyNode] } && IsDispose(onlyNode, context, aliases)) toRemove.Add(after);

        var body = loop.Body.Skip(start).ToList();
        bool Disposes(Node node) => IsDispose(node, context, aliases) || node is IfNode { Else: null or { Count: 0 }, Then: [var onlyNode] } && IsDispose(onlyNode, context, aliases);
        if (item is null)
        {
            if (NewItem(context, Expressions(body, Disposes), aliases) is not { } created) return false;
            item = created;
        }
        var element = item;
        Expr Replace(Expr node) => IsCurrentRead(context, node, aliases) ? new VarRef(element) : node;
        if (Expressions(body, Disposes).Any(expression => ExprMentions(ExprUtil.Map(expression, Replace), aliases))) return false;
        if (!CanMap(body, context, aliases)) return false;
        StripDisposeCalls(body, context, aliases);
        Map(body, Replace);
        foreach (int nodeIndex in toRemove.OrderByDescending(x => x)) nodes.RemoveAt(nodeIndex);
        int position = nodes.IndexOf(loop);
        if (element.Def is Assign) element.Def = null;
        nodes[position] = new ForEachNode(element, collection, body);
        return true;
    }

    private static bool IsCurrentRead(LoweringContext context, Expr expression, HashSet<Var> aliases) => expression switch
    {
        CallExpr { Args.Count: >= 1 } currentCall => MethodName(context, currentCall) == "get_Current" && ReceiverVar(currentCall.Args[0]) is { } receiver && aliases.Contains(receiver),
        FieldAccess { Object: var fieldObject } fieldAccess => ReceiverVar(fieldObject) is { } owner && aliases.Contains(owner) && IsCurrentField(context, fieldAccess.FieldIndex),
        _ => false,
    };

    private static Var? NewItem(LoweringContext context, IEnumerable<Expr> expressions, HashSet<Var> aliases)
    {
        Expr? read = null;
        foreach (var expression in expressions)
        {
            ExprUtil.Visit(expression, node => { if (read is null && IsCurrentRead(context, node, aliases)) read = node; });
            if (read is not null) break;
        }
        if (read is null) return null;
        var type = Il2CppLowering.TypeOf(context, read);
        if (!type.IsKnown) return null;
        var item = Il2CppLowering.NewTemp(type);
        context.Types[item] = type;
        return item;
    }

    private static bool CanMap(List<Node> nodes, LoweringContext context, HashSet<Var> aliases) => nodes.All(node => node switch
    {
        ForNode forNode => !Reads(forNode.Cond, context, aliases) && CanMap(forNode.Init, context, aliases) && CanMap(forNode.Step, context, aliases) && CanMap(forNode.Body, context, aliases),
        IfNode ifNode => CanMap(ifNode.Then, context, aliases) && (ifNode.Else is null || CanMap(ifNode.Else, context, aliases)),
        WhileNode whileNode => CanMap(whileNode.Body, context, aliases),
        DoWhileNode doWhileNode => CanMap(doWhileNode.Body, context, aliases),
        ForEachNode forEachNode => CanMap(forEachNode.Body, context, aliases),
        SwitchNode switchNode => switchNode.Cases.All(switchCase => CanMap(switchCase.Body, context, aliases)) && (switchNode.Default is null || CanMap(switchNode.Default, context, aliases)),
        TryNode tryNode => CanMap(tryNode.Body, context, aliases) && CanMap(tryNode.Handler, context, aliases),
        _ => true,
    });

    private static bool Reads(Expr expression, LoweringContext context, HashSet<Var> aliases)
    {
        bool found = false;
        ExprUtil.Visit(expression, node => { if (IsCurrentRead(context, node, aliases)) found = true; });
        return found;
    }

    private static void Map(List<Node> nodes, Func<Expr, Expr> mapper)
    {
        Expr Apply(Expr expression) => ExprUtil.Map(expression, mapper);
        foreach (var node in nodes)
        {
            switch (node)
            {
                case StmtNode stmtNode: stmtNode.Stmt.MapExprs(Apply); break;
                case IfNode ifNode: ifNode.Cond = Apply(ifNode.Cond); Map(ifNode.Then, mapper); if (ifNode.Else is not null) Map(ifNode.Else, mapper); break;
                case WhileNode whileNode: if (whileNode.Cond is not null) whileNode.Cond = Apply(whileNode.Cond); Map(whileNode.Body, mapper); break;
                case DoWhileNode doWhileNode: doWhileNode.Cond = Apply(doWhileNode.Cond); Map(doWhileNode.Body, mapper); break;
                case ForNode forNode: Map(forNode.Init, mapper); Map(forNode.Step, mapper); Map(forNode.Body, mapper); break;
                case ForEachNode forEachNode: forEachNode.Collection = Apply(forEachNode.Collection); Map(forEachNode.Body, mapper); break;
                case SwitchNode switchNode:
                    switchNode.Value = Apply(switchNode.Value);
                    foreach (var switchCase in switchNode.Cases) Map(switchCase.Body, mapper);
                    if (switchNode.Default is not null) Map(switchNode.Default, mapper);
                    break;
                case TryNode tryNode: Map(tryNode.Body, mapper); Map(tryNode.Handler, mapper); break;
                case ReturnNode { Value: { } returned } returnNode: returnNode.Value = Apply(returned); break;
                case ThrowNode throwNode: throwNode.Value = Apply(throwNode.Value); break;
            }
        }
    }

    private static bool OnlyDisposes(List<Node> handler, LoweringContext context, HashSet<Var> aliases)
    {
        if (handler.Count < 2 || handler[^1] is not RethrowNode) return false;
        return handler.Take(handler.Count - 1).All(node => IsDispose(node, context, aliases) || node is IfNode { Else: null or { Count: 0 }, Then: [var onlyNode] } && IsDispose(onlyNode, context, aliases));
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

    private static bool StatementMentions(Stmt statement, HashSet<Var> vars) => statement.Operands().Any(operand => ExprMentions(operand, vars));

    private static bool ExprMentions(Expr expression, HashSet<Var> vars)
    {
        bool found = false;
        ExprUtil.Visit(expression, node => { if (node is VarRef varRef && vars.Contains(varRef.Var)) found = true; });
        return found;
    }

    private static int CountMentions(List<Node> nodes, Var variable)
    {
        int count = 0;
        foreach (var expression in Expressions(nodes)) ExprUtil.Visit(expression, node => { if (node is VarRef varRef && varRef.Var == variable) count++; });
        return count;
    }

    private static IEnumerable<Expr> Expressions(IEnumerable<Node> nodes, Func<Node, bool>? skip = null)
    {
        foreach (var node in nodes)
        {
            if (skip is not null && skip(node)) continue;
            switch (node)
            {
                case StmtNode stmtNode: foreach (var operand in stmtNode.Stmt.Operands()) yield return operand; break;
                case IfNode ifNode:
                    yield return ifNode.Cond;
                    foreach (var inner in Expressions(ifNode.Then, skip)) yield return inner;
                    if (ifNode.Else is not null) foreach (var inner in Expressions(ifNode.Else, skip)) yield return inner;
                    break;
                case WhileNode whileNode:
                    if (whileNode.Cond is not null) yield return whileNode.Cond;
                    foreach (var inner in Expressions(whileNode.Body, skip)) yield return inner;
                    break;
                case DoWhileNode doWhileNode:
                    yield return doWhileNode.Cond;
                    foreach (var inner in Expressions(doWhileNode.Body, skip)) yield return inner;
                    break;
                case ForNode forNode:
                    yield return forNode.Cond;
                    foreach (var inner in Expressions(forNode.Init.Concat(forNode.Step).Concat(forNode.Body), skip)) yield return inner;
                    break;
                case ForEachNode forEachNode:
                    yield return forEachNode.Collection;
                    foreach (var inner in Expressions(forEachNode.Body, skip)) yield return inner;
                    break;
                case SwitchNode switchNode:
                    yield return switchNode.Value;
                    foreach (var inner in Expressions(switchNode.Cases.SelectMany(switchCase => switchCase.Body), skip)) yield return inner;
                    if (switchNode.Default is not null) foreach (var inner in Expressions(switchNode.Default, skip)) yield return inner;
                    break;
                case TryNode tryNode:
                    foreach (var inner in Expressions(tryNode.Body.Concat(tryNode.Handler), skip)) yield return inner;
                    break;
                case ReturnNode { Value: { } returned }: yield return returned; break;
                case ThrowNode throwNode: yield return throwNode.Value; break;
            }
        }
    }
}
