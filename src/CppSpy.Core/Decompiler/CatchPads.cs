using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

internal static class CatchPads
{
    private const string AssignableName = "il2cpp_class_is_assignable_from";

    private sealed record Pad(Block Entry, List<Block> Chain, List<Block> Trampolines, Block Accept, int TypeIndex, Assign? Caught, Stmt End, Block? Relay);

    public static bool Run(LoweringContext context)
    {
        var function = context.Fn;
        CfgEdit.Relink(function);
        var candidates = new HashSet<Var>();
        bool changed = false;
        foreach (var entry in function.Blocks.Where(block => block.Handler == HandlerKind.Catch).ToList())
        {
            if (Match(context, entry) is not { } pad || Removed(function, pad) is not { } removed) continue;
            candidates.UnionWith(removed);
            Apply(context, pad);
            CfgEdit.Relink(function);
            changed = true;
        }
        if (!changed) return false;
        CfgEdit.PruneUnreachable(function);
        FinallyPads.RemoveDeadAssigns(function, candidates);
        return true;
    }

    private static Pad? Match(LoweringContext context, Block entry)
    {
        var start = Dispatched(entry, out var exception) ?? entry;
        if (Untyped(context, entry, start, exception) is { } untyped) return untyped;
        if (start.Stmts is not [Assign { Value: CallExpr { Target: DirectTarget or NativeTarget, Args: [var first, ..] } beginCall } begin, ..] || !IsException(first, exception)) return null;
        var pointer = begin.Dst;
        var chain = start == entry ? new List<Block> { entry } : new List<Block> { entry, start };
        var block = start;
        while (block.Term is Jump { Target: var next })
        {
            if (next.Handler != HandlerKind.None || next.Preds.Count != 1 || chain.Contains(next)) return null;
            chain.Add(next);
            block = next;
        }
        if (block.Term is not CondJump test) return null;

        var statements = chain.Skip(chain.IndexOf(start)).SelectMany(member => member.Stmts.Take(member.Stmts.Count - 1)).Skip(1).ToList();
        if (statements.Any(statement => statement is not Assign)) return null;
        var assigns = statements.Cast<Assign>().ToList();
        var check = assigns.FirstOrDefault(assign => assign.Value is CallExpr { Args.Count: >= 2 } call && IsAssignable(context, call.Target));
        if (check is null || ((CallExpr)check.Value).Args is not [var classArg, var objectClass, ..] || !IsObjectClass(objectClass, pointer)) return null;
        if (assigns.Count(assign => assign != check && ExprUtil.HasCall(assign.Value)) > 1 || ClassIndex(context, classArg, assigns) is not { } typeIndex) return null;
        if (Branches(test, check.Dst) is not var (accept, reject)) return null;

        if (reject.Preds.Count != 1 || Cfg.NormalSuccessorsOf(reject).Any()) return null;
        var caught = accept.Stmts.Count > 0 && accept.Stmts[0] is Assign { Value: Load { Bytes: 8, Addr: VarRef { Var: var read } } } load && read == pointer ? load : null;
        int at = caught is null ? 0 : 1;
        if (at >= accept.Stmts.Count || accept.Stmts[at] is not ExprStmt { Value: CallExpr { Target: DirectTarget or NativeTarget } endCall } end || endCall.Target == beginCall.Target) return null;
        return Finish(context, entry, start, chain, accept, typeIndex, caught, end);
    }

    private static Pad? Untyped(LoweringContext context, Block entry, Block start, Var? exception)
    {
        if (ObjectIndex(context.P) is not { } typeIndex || start.Term is not Jump { Target: var accept }) return null;
        var chain = start == entry ? new List<Block> { entry } : new List<Block> { entry, start };
        var body = start.Stmts.Take(start.Stmts.Count - 1).ToArray();
        if (body is [ExprStmt { Value: CallExpr { Target: DirectTarget or NativeTarget, Args: [CallExpr { Target: DirectTarget or NativeTarget, Args: [var nested, ..] } inner, ..] } outer } both]
            && outer.Target != inner.Target && IsException(nested, exception))
            return Finish(context, entry, start, chain, accept, typeIndex, null, both);
        if (body is not [Assign { Value: CallExpr { Target: DirectTarget or NativeTarget, Args: [var first, ..] } beginCall } begin, .. var rest] || !IsException(first, exception)) return null;
        var caught = rest is [Assign { Value: Load { Bytes: 8, Addr: VarRef { Var: var read } } } load, ..] && read == begin.Dst ? load : null;
        if (rest.Length != (caught is null ? 1 : 2) || rest[^1] is not ExprStmt { Value: CallExpr { Target: DirectTarget or NativeTarget, Args: [VarRef { Var: var ended }, ..] } endCall } end) return null;
        return ended == begin.Dst && endCall.Target != beginCall.Target ? Finish(context, entry, start, chain, accept, typeIndex, caught, end) : null;
    }

    private static int? ObjectIndex(Il2CppProgram program)
    {
        int definition = program.TypeTable.ObjectDef;
        return definition >= 0 && definition < program.Meta.Types.Length ? program.Meta.Types[definition].ByvalTypeIndex : null;
    }

    private static Pad? Finish(LoweringContext context, Block entry, Block start, List<Block> chain, Block accept, int typeIndex, Assign? caught, Stmt end)
    {
        if (accept.Handler != HandlerKind.None || accept.Preds.Count != 1 || chain.Contains(accept)) return null;
        Block? relay = null;
        if (start != entry)
        {
            var foreign = Foreign(entry, start);
            relay = RelayTarget(foreign);
            if (relay is null && !FinallyPads.IsNoise([foreign], FinallyPads.NormalWorld(context.Fn), [.. chain, accept], entry, start, [])) return null;
        }
        var trampolines = entry.Preds.Where(predecessor => IsTrampoline(predecessor, entry)).ToList();
        return new Pad(entry, chain, trampolines, accept, typeIndex, caught, end, relay);
    }

    private static Block? Dispatched(Block entry, out Var? exception)
    {
        exception = null;
        if (entry.Term is not CondJump dispatch) return null;
        Var? selector = null;
        foreach (var statement in entry.Stmts.Take(entry.Stmts.Count - 1))
        {
            if (statement is not Assign { Value: Intrinsic { Name: var name } } assign) return null;
            if (name == Lifter.ExceptionName) exception = assign.Dst;
            else if (name == Lifter.SelectorName) selector = assign.Dst;
            else return null;
        }
        return FinallyPads.CaughtTarget(dispatch, selector) is { Handler: HandlerKind.None, Preds.Count: 1 } caught ? caught : null;
    }

    private static Block Foreign(Block entry, Block start)
    {
        var dispatch = (CondJump)entry.Term!;
        return dispatch.IfTrue == start ? dispatch.IfFalse : dispatch.IfTrue;
    }

    private static Block? RelayTarget(Block foreign) =>
        foreign.Handler == HandlerKind.None && foreign.Preds.Count == 1 && foreign.Term is Jump { Target: var target } && target.Preds.Count > 1
        && foreign.Stmts.Take(foreign.Stmts.Count - 1).All(statement => statement is Assign assign && !ExprUtil.HasCall(assign.Value)) ? target : null;

    private static bool IsException(Expr expression, Var? exception) => expression switch
    {
        Intrinsic { Name: Lifter.ExceptionName } => true,
        VarRef { Var: var variable } => exception is not null && variable == exception,
        _ => false,
    };

    private static bool IsAssignable(LoweringContext context, CallTarget target) => target switch
    {
        NativeTarget { Name: AssignableName } => true,
        DirectTarget { Address: var address } => context.Image.FunctionAt(address) is { } function && function.Addr == address && function.Name == AssignableName || context.Env.Roles.Lookup(address)?.Name == AssignableName,
        _ => false,
    };

    private static bool IsObjectClass(Expr expression, Var pointer) =>
        expression is Load { Bytes: 8, Addr: Load { Bytes: 8, Addr: VarRef { Var: var read } } } && read == pointer;

    private static int? ClassIndex(LoweringContext context, Expr classArg, List<Assign> assigns)
    {
        if (classArg is ClassOf direct) return direct.TypeIndex;
        if (classArg is not VarRef { Var: var variable } || assigns.LastOrDefault(assign => assign.Dst == variable) is not { } helper) return null;
        if (helper.Value is ClassOf assigned) return assigned.TypeIndex;
        if (helper.Value is not CallExpr { Target: DirectTarget, Args: [Const { Value: var slot }, ..] }) return null;
        return context.Env.Slots.TryGetValue((ulong)slot, out var usage) && usage.Kind == Il2CppProgram.UsageKind.TypeInfo ? usage.Index : null;
    }

    private static (Block Accept, Block Reject)? Branches(CondJump test, Var result)
    {
        if (test.Cond is not Cmp { Cc: Cc.Eq or Cc.Ne, B: Const { Value: 0 } } compare || !IsResult(compare.A, result)) return null;
        return compare.Cc == Cc.Eq ? (test.IfFalse, test.IfTrue) : (test.IfTrue, test.IfFalse);
    }

    private static bool IsResult(Expr expression, Var result) => expression switch
    {
        Bin { Op: BinOp.And, A: var masked, B: Const { Value: 1 } } => IsResult(masked, result),
        Trunc truncated => IsResult(truncated.A, result),
        VarRef { Var: var variable } => variable == result,
        _ => false,
    };

    private static bool IsTrampoline(Block block, Block entry) =>
        block.Handler != HandlerKind.None && block.Term is Jump { Target: var target } && target == entry
        && block.Stmts.Take(block.Stmts.Count - 1).All(statement => statement is Assign assign && !ExprUtil.HasCall(assign.Value));

    private static IEnumerable<Block> Successors(Block block, Pad pad)
    {
        if (block == pad.Entry) { yield return pad.Accept; yield break; }
        foreach (var successor in Cfg.NormalSuccessorsOf(block)) yield return successor;
        if (block.Unwind is { } unwind) yield return pad.Trampolines.Contains(unwind) ? pad.Entry : unwind;
    }

    private static HashSet<Var>? Removed(IrFunction function, Pad pad)
    {
        var kept = new HashSet<Block>();
        var work = new Stack<Block>();
        work.Push(function.Entry);
        while (work.Count > 0)
        {
            var block = work.Pop();
            if (!kept.Add(block)) continue;
            foreach (var successor in Successors(block, pad)) work.Push(successor);
        }
        if (!kept.Contains(pad.Entry) || pad.Relay is not null && !kept.Contains(pad.Relay)) return null;

        var removed = new HashSet<Stmt> { pad.End };
        if (pad.Caught is not null) removed.Add(pad.Caught);
        var gone = function.Blocks.Where(block => !kept.Contains(block) || pad.Chain.Contains(block)).ToList();
        var defined = new HashSet<Var>();
        foreach (var block in pad.Chain.Concat(pad.Trampolines))
            foreach (var statement in block.Stmts) defined.UnionWith(statement.Defs());
        foreach (var statement in removed) defined.UnionWith(statement.Defs());
        if (pad.Caught is not null) defined.Remove(pad.Caught.Dst);

        foreach (var block in kept.Where(block => !pad.Chain.Contains(block)))
            foreach (var statement in block.Stmts.Where(statement => !removed.Contains(statement)))
                foreach (var operand in statement.Operands())
                    if (Uses(operand, defined)) return null;
        var used = FinallyPads.UsedIn(function, gone);
        foreach (var operand in removed.SelectMany(statement => statement.Operands())) ExprUtil.Visit(operand, node => { if (node is VarRef varRef) used.Add(varRef.Var); });
        return used;
    }

    private static bool Uses(Expr expression, HashSet<Var> variables)
    {
        bool found = false;
        ExprUtil.Visit(expression, node => { if (node is VarRef { Var: var variable } && variables.Contains(variable)) found = true; });
        return found;
    }

    private static void Apply(LoweringContext context, Pad pad)
    {
        var entry = pad.Entry;
        ulong address = entry.Stmts[0].Addr;
        foreach (var member in pad.Chain) member.Stmts.Clear();
        if (pad.Caught is not null)
        {
            entry.Stmts.Add(new Assign(pad.Caught.Dst, new Intrinsic(Lifter.ExceptionName, new List<Expr>())) { Addr = address, Block = entry });
            context.Types[pad.Caught.Dst] = context.Model.ToCs(context.P.TypeTable.Get(pad.TypeIndex));
            pad.Accept.Stmts.Remove(pad.Caught);
        }
        entry.Stmts.Add(new Jump(pad.Accept) { Addr = address, Block = entry });
        pad.Accept.Stmts.Remove(pad.End);
        entry.Unwind = null;
        entry.CatchType = pad.TypeIndex;
        foreach (var block in context.Fn.Blocks)
            if (block.Unwind is { } unwind && pad.Trampolines.Contains(unwind)) block.Unwind = entry;
    }
}
