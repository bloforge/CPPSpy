using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    private static Expr Peel(Expr expression, int depth = 8)
    {
        while (depth-- > 0)
        {
            switch (expression)
            {
                case Trunc t: expression = t.A; continue;
                case Ext x: expression = x.A; continue;
                case VarRef { Var.Def: Assign a } when !ExprUtil.HasCall(a.Value): expression = a.Value; continue;
            }
            break;
        }
        return expression;
    }

    private static void SplitOffset(Expr addr, out Expr baseExpr, out long off)
    {
        addr = Peel(addr);
        if (addr is Bin { Op: BinOp.Add, B: Const c } b) { baseExpr = b.A; off = c.Value; }
        else { baseExpr = addr; off = 0; }
    }

    private sealed record CastMatch(Block Head, Block Probe, Block Ok, Block Fail, Block Join, PhiNode Result, Expr Obj, int TypeIndex);

    public static bool RecognizeCasts(LoweringContext context)
    {
        bool any = false;
        foreach (var probe in context.Fn.Blocks.ToList())
        {
            if (!context.Fn.Blocks.Contains(probe) || probe.Term is not CondJump conditionalJump) continue;
            var match = MatchClassTest(probe, conditionalJump);
            if (match is null) continue;
            ApplyCast(context, match);
            any = true;
        }
        return any;
    }

    private static CastMatch? MatchClassTest(Block probe, CondJump conditionalJump)
    {
        if (Peel(conditionalJump.Cond) is not Cmp { Cc: Cc.Hs or Cc.Lo } cmp) return null;
        bool hs = cmp.Cc == Cc.Hs;
        Block ok = hs ? conditionalJump.IfTrue : conditionalJump.IfFalse, fail = hs ? conditionalJump.IfFalse : conditionalJump.IfTrue;
        if (Peel(cmp.A) is not Load { Bytes: 1 } la || Peel(cmp.B) is not Load { Bytes: 1 } lb) return null;
        SplitOffset(la.Addr, out var klassExpr, out long offA);
        SplitOffset(lb.Addr, out var targetExpr, out long offB);
        if (offA != offB || offA == 0 || Peel(targetExpr) is not ClassOf targetClass) return null;
        if (Peel(klassExpr) is not Load { Bytes: 8 } klassLoad) return null;
        SplitOffset(klassLoad.Addr, out var obj, out long klassOff);
        if (klassOff != 0 || obj is Const) return null;

        if (ok.Preds.Count != 1 || ok.Term is not Jump okJump) return null;
        var join = okJump.Target;
        PhiNode? result = null;
        foreach (var phi in join.Phis)
        {
            if (!phi.Inputs.TryGetValue(ok, out var input)) continue;
            if (Peel(input) is Select { IfFalse: Const { Value: 0 } } sel && sel.IfTrue.Equals(obj) && Peel(sel.Cond) is Cmp { Cc: Cc.Eq } eq
                && (Peel(eq.A) is ClassOf c1 && c1.TypeIndex == targetClass.TypeIndex || Peel(eq.B) is ClassOf c2 && c2.TypeIndex == targetClass.TypeIndex))
            {
                result = phi;
                break;
            }
        }
        if (result is null) return null;

        bool failIsJoin = fail == join;
        if (!failIsJoin && !(fail.Phis.Count == 0 && fail.Stmts.Count == 1 && fail.Term is Jump failJump && failJump.Target == join)) return null;
        if (!result.Inputs.TryGetValue(failIsJoin ? probe : fail, out var failInput) || Peel(failInput) is not Const { Value: 0 }) return null;

        Block head = probe;
        if (probe.Preds.Count == 1 && probe.Preds[0] != probe && probe.Preds[0].Term is CondJump headJump && Peel(headJump.Cond) is Cmp { Cc: Cc.Eq or Cc.Ne } nc
            && ((nc.A.Equals(obj) && Peel(nc.B) is Const { Value: 0 }) || (nc.B.Equals(obj) && Peel(nc.A) is Const { Value: 0 })))
        {
            var nullTarget = nc.Cc == Cc.Eq ? headJump.IfTrue : headJump.IfFalse;
            var nonNull = nc.Cc == Cc.Eq ? headJump.IfFalse : headJump.IfTrue;
            if (nonNull == probe && (nullTarget == fail || nullTarget == join)) head = probe.Preds[0];
        }
        if (!failIsJoin && fail.Preds.Any(p => p != head && p != probe)) return null;

        var inside = new HashSet<Block> { probe, ok };
        var defined = new HashSet<Var>();
        foreach (var block in inside) foreach (var statement in block.Stmts) foreach (var definition in statement.Defs()) defined.Add(definition);
        foreach (var phiBlock in inside) foreach (var phi in phiBlock.Phis) defined.Add(phi.Dst);
        if (defined.Count > 0)
        {
            bool escapes = false;
            foreach (var reachableBlock in AllReachable(join).Concat(AllReachable(fail)).Distinct())
            {
                if (inside.Contains(reachableBlock)) continue;
                foreach (var blockStatement in reachableBlock.Stmts)
                    foreach (var operand in blockStatement.Operands())
                        ExprUtil.Visit(operand, n => { if (n is VarRef r && defined.Contains(r.Var)) escapes = true; });
                foreach (var phi in reachableBlock.Phis)
                    foreach (var (pb, inp) in phi.Inputs)
                    {
                        if (phi == result && pb == ok) continue;
                        if (inside.Contains(pb)) continue;
                        ExprUtil.Visit(inp, n => { if (n is VarRef r && defined.Contains(r.Var)) escapes = true; });
                    }
            }
            if (escapes) return null;
        }

        foreach (var phi in join.Phis)
        {
            if (phi == result) continue;
            Expr? seen = null;
            foreach (var predecessorBlock in new[] { ok, probe, fail, head })
            {
                if (!phi.Inputs.TryGetValue(predecessorBlock, out var phiInput) || (predecessorBlock == fail && failIsJoin)) continue;
                if (seen is not null && !seen.Equals(phiInput)) return null;
                seen = phiInput;
            }
        }
        return new CastMatch(head, probe, ok, fail, join, result, obj, targetClass.TypeIndex);
    }

    private static IEnumerable<Block> AllReachable(Block start)
    {
        var seen = new HashSet<Block>();
        var stack = new Stack<Block>();
        stack.Push(start);
        while (stack.Count > 0)
        {
            DecompileBudget.Check();
            var block = stack.Pop();
            if (!seen.Add(block)) continue;
            yield return block;
            foreach (var successor in block.Succs) stack.Push(successor);
        }
    }

    private static void ApplyCast(LoweringContext context, CastMatch match)
    {
        var function = context.Fn;
        var type = context.Model.ToCs(context.P.TypeTable.Get(match.TypeIndex));
        var castVar = NewTemp(type);
        var assign = new Assign(castVar, new IsInstOf(match.Obj, match.TypeIndex, false)) { Addr = match.Head.Term?.Addr ?? 0, Block = match.Head };
        castVar.Def = assign;

        bool failIsJoin = match.Fail == match.Join;
        foreach (var phi in match.Join.Phis)
        {
            if (phi == match.Result)
            {
                phi.Inputs.Remove(match.Ok);
                phi.Inputs.Remove(match.Probe);
                if (!failIsJoin) phi.Inputs.Remove(match.Fail);
                phi.Inputs[match.Head] = new VarRef(castVar);
                continue;
            }
            Expr? value = null;
            foreach (var predecessorBlock in new[] { match.Ok, match.Probe, match.Fail, match.Head })
                if (phi.Inputs.TryGetValue(predecessorBlock, out var input) && !(predecessorBlock == match.Fail && failIsJoin)) value ??= input;
            phi.Inputs.Remove(match.Ok);
            phi.Inputs.Remove(match.Probe);
            if (!failIsJoin) phi.Inputs.Remove(match.Fail);
            if (value is not null) phi.Inputs[match.Head] = value;
        }
        match.Head.Stmts.Insert(match.Head.Stmts.Count - 1, assign);
        CfgEdit.SetTerminator(function, match.Head, new Jump(match.Join));
        CfgEdit.PruneUnreachable(function);
    }
}
