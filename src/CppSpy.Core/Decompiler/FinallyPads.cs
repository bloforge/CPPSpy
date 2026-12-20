namespace CppSpy.Core.Decompiler;

internal static class FinallyPads
{
    private const int MaxRegionBlocks = 8;
    private const int MaxNoiseBlocks = 48;

    private sealed record Pad(Block Entry, List<Block> Trampolines, Block Body, Block Test, List<Block> Region, List<long> Slots);

    public static bool Run(LoweringContext context)
    {
        var function = context.Fn;
        CfgEdit.Relink(function);
        var normal = NormalWorld(function);
        var pads = new List<Pad>();
        foreach (var block in function.Blocks)
            if (block.Handler == HandlerKind.Catch && !normal.Contains(block) && Match(function, block, normal) is { } pad) pads.Add(pad);
        if (pads.Count == 0) return false;

        var accepted = new List<Pad>();
        if (Safe(function, pads)) accepted = pads;
        else foreach (var pad in pads) if (Safe(function, accepted.Append(pad).ToList())) accepted.Add(pad);
        if (accepted.Count == 0) return false;

        var usedInRemoved = UsedIn(function, Removed(function, accepted));
        var slots = accepted.SelectMany(pad => pad.Slots).ToHashSet();
        foreach (var pad in accepted)
        {
            var captures = Captures(function, pad, normal, context);
            slots.UnionWith(captures.Keys);
            Apply(function, pad, captures);
        }
        CfgEdit.PruneUnreachable(function);
        RemoveDeadAssigns(function, usedInRemoved);
        RemoveFinallyObject(function, slots);
        return true;
    }

    internal static HashSet<Block> NormalWorld(IrFunction function)
    {
        var seen = new HashSet<Block>();
        var stack = new Stack<Block>();
        stack.Push(function.Entry);
        while (stack.Count > 0)
        {
            var block = stack.Pop();
            if (!seen.Add(block)) continue;
            foreach (var successor in Cfg.NormalSuccessorsOf(block)) if (successor.Handler == HandlerKind.None) stack.Push(successor);
        }
        return seen;
    }

    private static Pad? Match(IrFunction function, Block entry, HashSet<Block> normal)
    {
        if (entry.Term is not CondJump selectorJump) return null;
        Var? exception = null, selector = null;
        foreach (var statement in entry.Stmts)
        {
            if (statement is Terminator) continue;
            if (statement is not Assign { Value: Intrinsic { Name: var name } } assign) return null;
            if (name == Lifter.ExceptionName) exception = assign.Dst;
            else if (name == Lifter.SelectorName) selector = assign.Dst;
            else return null;
        }
        if (CaughtTarget(selectorJump, selector) is not { } caught) return null;
        var foreign = caught == selectorJump.IfTrue ? selectorJump.IfFalse : selectorJump.IfTrue;

        if (caught.Handler != HandlerKind.None || caught.Preds.Count != 1 || caught.Term is not Jump { Target: var body }) return null;
        var statements = caught.Stmts.Take(caught.Stmts.Count - 1).ToList();
        if (statements.Count < 3) return null;
        if (statements[0] is not Assign { Value: CallExpr { Target: DirectTarget beginTarget, Args.Count: >= 1 } begin } beginAssign || !IsException(begin.Args[0], exception)) return null;
        if (statements[1] is not Assign { Value: Load { Bytes: 8, Addr: VarRef { Var: var pointer } } } caughtAssign || pointer != beginAssign.Dst) return null;
        var slots = new List<long>();
        for (int i = 2; i < statements.Count - 1; i++)
        {
            if (statements[i] is not StoreStmt { Bytes: 8, Address: StackAddr slot, Value: VarRef { Var: var stored } } || stored != caughtAssign.Dst) return null;
            slots.Add(slot.Offset);
        }
        if (CallOf(statements[^1]) is not { Target: DirectTarget endTarget, Args.Count: >= 1 } end || end.Args[0] is not VarRef { Var: var ended } || ended != pointer || endTarget == beginTarget) return null;

        var caughtVar = caughtAssign.Dst;
        if (body.Handler != HandlerKind.None || body.Preds.Count != 1 || body.Preds[0] != caught) return null;
        if (FinallyRegion(body, caughtVar) is not var (region, test, raise)) return null;
        if (raise.Stmts.Count == 0 || CallOf(raise.Stmts[0]) is not { Target: DirectTarget, Args.Count: >= 1 } raiseCall || raiseCall.Args[0] is not VarRef { Var: var raised } || raised != caughtVar) return null;

        var seeds = new List<Block> { foreign, raise };
        if (caught.Unwind is { } caughtPad) seeds.Add(caughtPad);
        foreach (var member in region) if (member.Unwind is { } memberPad) seeds.Add(memberPad);
        var copies = region.SelectMany(block => block.Stmts).OfType<ExprStmt>().Select(statement => statement.Value).OfType<CallExpr>().ToHashSet();
        if (!IsNoise(seeds, normal, region, entry, caught, copies)) return null;
        if (region.Any(normal.Contains) || normal.Contains(caught)) return null;

        var trampolines = function.Blocks.Where(block => block != entry && IsTrampoline(block, entry, normal)).ToList();
        if (trampolines.Append(entry).SelectMany(FallsInto).Any(block => !EndsInCall(block))) return null;
        return new Pad(entry, trampolines, body, test, region, slots);
    }

    internal static Block? CaughtTarget(CondJump jump, Var? selector)
    {
        if (jump.Cond is not Cmp { Cc: Cc.Eq or Cc.Ne, B: Const { Value: 1 } } compare || !IsSelector(compare.A, selector)) return null;
        return compare.Cc == Cc.Eq ? jump.IfTrue : jump.IfFalse;
    }

    private static bool IsSelector(Expr expression, Var? selector) => Peel(expression) switch
    {
        VarRef { Var: var variable } => variable == selector,
        Intrinsic { Name: Lifter.SelectorName } => true,
        _ => false,
    };

    private static bool IsException(Expr expression, Var? exception) => expression switch
    {
        VarRef { Var: var variable } => variable == exception,
        Intrinsic { Name: Lifter.ExceptionName } => true,
        _ => false,
    };

    private static Expr Peel(Expr expression)
    {
        while (expression is Trunc or Ext) expression = expression is Trunc truncation ? truncation.A : ((Ext)expression).A;
        return expression;
    }

    private static CallExpr? CallOf(Stmt statement) => statement switch
    {
        ExprStmt { Value: CallExpr call } => call,
        Assign { Value: CallExpr call } => call,
        _ => null,
    };

    private static (List<Block> Region, Block Test, Block Raise)? FinallyRegion(Block body, Var caught)
    {
        var region = new List<Block>();
        var work = new Queue<Block>();
        work.Enqueue(body);
        Block? test = null, raise = null;
        while (work.Count > 0)
        {
            var block = work.Dequeue();
            if (region.Contains(block)) continue;
            if (block.Handler != HandlerKind.None || region.Count >= MaxRegionBlocks) return null;
            region.Add(block);
            if (block.Term is CondJump jump && RaiseTarget(jump, caught) is { } target)
            {
                if (test is not null) return null;
                test = block;
                raise = target;
                continue;
            }
            if (block.Term is not (Jump or CondJump or SwitchJump)) return null;
            foreach (var successor in Cfg.NormalSuccessorsOf(block)) work.Enqueue(successor);
        }
        if (test is null || raise is null) return null;
        foreach (var block in region)
        {
            if (block != body && block.Preds.Any(predecessor => !region.Contains(predecessor))) return null;
            foreach (var statement in block.Stmts)
            {
                if (statement == test.Term) continue;
                if (statement.Operands().Any(operand => Mentions(operand, caught))) return null;
            }
        }
        return (region, test, raise);
    }

    private static Block? RaiseTarget(CondJump jump, Var caught)
    {
        if (jump.Cond is not Cmp { Cc: Cc.Eq or Cc.Ne, B: Const { Value: 0 } or NullConst } compare || Peel(compare.A) is not VarRef { Var: var tested } || tested != caught) return null;
        return compare.Cc == Cc.Eq ? jump.IfFalse : jump.IfTrue;
    }

    internal static bool IsNoise(List<Block> seeds, HashSet<Block> normal, List<Block> region, Block entry, Block caught, HashSet<CallExpr> copies)
    {
        var seen = new HashSet<Block>();
        var stack = new Stack<Block>(seeds);
        while (stack.Count > 0)
        {
            var block = stack.Pop();
            if (!seen.Add(block)) continue;
            if (seen.Count > MaxNoiseBlocks || normal.Contains(block) || region.Contains(block) || block == entry || block == caught) return false;
            if (block.Term is Return or ThrowStmt or IndirectJump or SwitchJump) return false;
            foreach (var statement in block.Stmts)
            {
                if (statement is ExprStmt { Value: CallExpr copy } && copies.Contains(copy)) continue;
                if (statement is StoreStmt or AsmStmt) return false;
                if (statement is CallStmt { Target: not DirectTarget }) return false;
                if (statement.Operands().Any(CallsManagedCode)) return false;
            }
            foreach (var successor in Cfg.SuccessorsOf(block)) stack.Push(successor);
        }
        return true;
    }

    private static bool CallsManagedCode(Expr expression)
    {
        bool found = false;
        ExprUtil.Visit(expression, node => { if (node is CallExpr { Target: not DirectTarget }) found = true; });
        return found;
    }

    private static IEnumerable<Block> FallsInto(Block pad) => pad.Preds.Where(predecessor => predecessor.Handler == HandlerKind.None && Cfg.NormalSuccessorsOf(predecessor).Contains(pad));

    private static bool EndsInCall(Block block) =>
        block.Term is Jump && block.Stmts.Count >= 2 && CallOf(block.Stmts[^2]) is not null;

    private static bool IsTrampoline(Block block, Block entry, HashSet<Block> normal)
    {
        if (block.Handler == HandlerKind.None || normal.Contains(block) || block.Term is not Jump { Target: var target } || target != entry) return false;
        return block.Stmts.Take(block.Stmts.Count - 1).All(statement => statement is Assign assign && !ExprUtil.HasCall(assign.Value));
    }

    private static Block? UnwindAfter(Block block, List<Pad> pads)
    {
        if (block.Unwind is not { } unwind || pads.Any(pad => pad.Region.Contains(block))) return null;
        return pads.FirstOrDefault(pad => unwind == pad.Entry || pad.Trampolines.Contains(unwind))?.Body ?? unwind;
    }

    private static HashSet<Block> Kept(IrFunction function, List<Pad> pads)
    {
        var tests = pads.Select(pad => pad.Test).ToHashSet();
        var seen = new HashSet<Block>();
        var stack = new Stack<Block>();
        stack.Push(function.Entry);
        while (stack.Count > 0)
        {
            var block = stack.Pop();
            if (!seen.Add(block)) continue;
            if (!tests.Contains(block)) foreach (var successor in Cfg.NormalSuccessorsOf(block)) if (!pads.Any(pad => successor == pad.Entry || pad.Trampolines.Contains(successor))) stack.Push(successor);
            if (UnwindAfter(block, pads) is { } unwind) stack.Push(unwind);
        }
        return seen;
    }

    private static List<Block> Removed(IrFunction function, List<Pad> pads)
    {
        var kept = Kept(function, pads);
        return function.Blocks.Where(block => !kept.Contains(block)).ToList();
    }

    private static bool Safe(IrFunction function, List<Pad> pads)
    {
        var kept = Kept(function, pads);
        if (pads.Any(pad => !kept.Contains(pad.Body))) return false;
        var tests = pads.Select(pad => pad.Test).ToHashSet();
        var defined = new HashSet<Var>();
        foreach (var block in function.Blocks.Where(block => !kept.Contains(block)))
            foreach (var statement in block.Stmts) defined.UnionWith(statement.Defs());
        if (defined.Count == 0) return true;
        var used = new HashSet<Var>();
        foreach (var block in kept)
            foreach (var statement in block.Stmts)
            {
                if (tests.Contains(block) && statement == block.Term) continue;
                foreach (var operand in statement.Operands()) ExprUtil.Visit(operand, node => { if (node is VarRef varRef) used.Add(varRef.Var); });
            }
        return !used.Overlaps(defined);
    }

    internal static HashSet<Var> UsedIn(IrFunction function, List<Block> blocks)
    {
        var used = new HashSet<Var>();
        foreach (var block in blocks)
            foreach (var statement in block.Stmts)
                foreach (var operand in statement.Operands())
                    ExprUtil.Visit(operand, node => { if (node is VarRef varRef) used.Add(varRef.Var); });
        return used;
    }

    private static Dictionary<long, Expr> Captures(IrFunction function, Pad pad, HashSet<Block> normal, LoweringContext context)
    {
        var slots = new HashSet<long>();
        foreach (var block in pad.Region)
            foreach (var statement in block.Stmts)
                foreach (var operand in statement.Operands())
                    ExprUtil.Visit(operand, node => { if (node is Load { Bytes: 8, Addr: StackAddr slot }) slots.Add(slot.Offset); });

        var members = function.Blocks.Where(block => normal.Contains(block) && block.Unwind is { } unwind && (unwind == pad.Entry || pad.Trampolines.Contains(unwind))).ToList();
        var captures = new Dictionary<long, Expr>();
        foreach (long slot in slots)
        {
            if (!OnlyStored(function, normal, slot) || ReachingStore(members, normal, slot) is not { Value: StackAddr address }) continue;
            var local = context.Locals.FirstOrDefault(candidate => candidate.Offset == address.Offset);
            captures[slot] = local is null ? address : new AddrOf(new VarRef(local.Var));
        }
        return captures;
    }

    private static bool OnlyStored(IrFunction function, HashSet<Block> normal, long slot)
    {
        int stores = 0, mentions = 0;
        foreach (var block in function.Blocks.Where(normal.Contains))
            foreach (var statement in block.Stmts)
            {
                if (IsSlotStore(statement, slot)) stores++;
                foreach (var operand in statement.Operands()) ExprUtil.Visit(operand, node => { if (node is StackAddr { Offset: var offset } && offset == slot) mentions++; });
            }
        return stores > 0 && stores == mentions;
    }

    private static StoreStmt? ReachingStore(List<Block> members, HashSet<Block> normal, long slot)
    {
        StoreStmt? found = null;
        var seen = new HashSet<Block>();
        var work = new Stack<Block>(members);
        while (work.Count > 0)
        {
            var block = work.Pop();
            if (!seen.Add(block)) continue;
            if (block.Stmts.LastOrDefault(statement => IsSlotStore(statement, slot)) is StoreStmt store)
            {
                if (found is not null && found != store) return null;
                found = store;
                continue;
            }
            if (block.Preds.Count == 0) return null;
            foreach (var predecessor in block.Preds.Where(normal.Contains)) work.Push(predecessor);
        }
        return found;
    }

    private static void Apply(IrFunction function, Pad pad, Dictionary<long, Expr> captures)
    {
        var rethrow = new Block(pad.Test.Term!.Addr) { Index = function.Blocks.Count };
        var call = new CallStmt(new NativeTarget("rethrow")) { NoReturn = true, Addr = pad.Test.Term.Addr, Block = rethrow };
        call.Args.Add(new Intrinsic(Lifter.ExceptionName, new List<Expr>()));
        rethrow.Stmts.Add(call);
        rethrow.Stmts.Add(new Unreachable { Addr = pad.Test.Term.Addr, Block = rethrow });
        function.Blocks.Add(rethrow);

        pad.Test.Stmts[^1] = new Jump(rethrow) { Addr = pad.Test.Term.Addr, Block = pad.Test };
        foreach (var block in pad.Trampolines.Append(pad.Entry).SelectMany(FallsInto).ToList())
            block.Stmts[^1] = new Unreachable { Addr = block.Term!.Addr, Block = block, Reason = "call does not return" };
        pad.Body.Handler = HandlerKind.Cleanup;
        foreach (var block in pad.Region)
        {
            block.Unwind = null;
            foreach (var statement in block.Stmts) statement.MapExprs(operand => ExprUtil.Map(operand, node => Captured(node, captures)));
        }
        foreach (var block in function.Blocks)
            if (block.Unwind is { } unwind && (unwind == pad.Entry || pad.Trampolines.Contains(unwind))) block.Unwind = pad.Body;
    }

    private static Expr Captured(Expr node, Dictionary<long, Expr> captures) => node switch
    {
        Load { Bytes: 8, Addr: StackAddr slot } when captures.TryGetValue(slot.Offset, out var captured) => captured,
        Load { Bytes: 8, Addr: AddrOf { Inner: VarRef inner } } => inner,
        _ => node,
    };

    internal static void RemoveDeadAssigns(IrFunction function, HashSet<Var> candidates)
    {
        for (bool changed = true; changed;)
        {
            changed = false;
            var used = UsedIn(function, function.Blocks);
            foreach (var block in function.Blocks)
            {
                var dead = block.Stmts.Where(statement => statement is Assign assign && candidates.Contains(assign.Dst) && !used.Contains(assign.Dst) && !ExprUtil.HasCall(assign.Value)).ToList();
                if (dead.Count == 0) continue;
                foreach (var statement in dead)
                {
                    block.Stmts.Remove(statement);
                    ExprUtil.Visit(((Assign)statement).Value, node => { if (node is VarRef varRef) candidates.Add(varRef.Var); });
                }
                changed = true;
            }
        }
    }

    private static void RemoveFinallyObject(IrFunction function, HashSet<long> slots)
    {
        foreach (long slot in slots)
        {
            int mentions = 0, stores = 0;
            foreach (var statement in function.Blocks.SelectMany(block => block.Stmts))
            {
                if (IsSlotStore(statement, slot)) stores++;
                foreach (var operand in statement.Operands()) ExprUtil.Visit(operand, node => { if (node is StackAddr { Offset: var offset } && offset == slot) mentions++; });
            }
            if (stores == 0 || stores != mentions) continue;
            foreach (var block in function.Blocks) block.Stmts.RemoveAll(statement => IsSlotStore(statement, slot));
        }
    }

    private static bool IsSlotStore(Stmt statement, long slot) =>
        statement is StoreStmt { Bytes: 8, Address: StackAddr { Offset: var offset } } && offset == slot;

    private static bool Mentions(Expr expression, Var variable)
    {
        bool found = false;
        ExprUtil.Visit(expression, node => { if (node is VarRef { Var: var used } && used == variable) found = true; });
        return found;
    }
}
