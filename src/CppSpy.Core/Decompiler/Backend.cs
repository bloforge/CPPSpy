namespace CppSpy.Core.Decompiler;

public static class Backend
{
    public static bool DuplicateSmallReturns(IrFunction function)
    {
        bool anyChanged = false;
        foreach (var block in function.Blocks.ToList())
        {
            if (block.Term is not Return || block == function.Entry || block.Unwind is not null || block.Preds.Count < 2 || block.Preds.Count > 6 || block.Phis.Count == 0 || block.Stmts.Count > 8) continue;

            if (block.Stmts.Any(s => s is not (Assign or ExprStmt or Return)) || block.Stmts.Count(s => s is ExprStmt || (s is Assign callAssign && ExprUtil.HasCall(callAssign.Value))) > 2) continue;
            foreach (var predecessor in block.Preds.ToList())
            {
                var replacements = new Dictionary<Var, Expr>();
                foreach (var phi in block.Phis) replacements[phi.Dst] = phi.Inputs.TryGetValue(predecessor, out var input) ? input : new Undef();
                var blockCopy = new Block(block.Addr) { Index = function.Blocks.Count };
                foreach (var statement in block.Stmts)
                {
                    Expr Apply(Expr expression) => ExprUtil.Map(expression, n => n is VarRef varRef && replacements.TryGetValue(varRef.Var, out var replacement) ? replacement : n);
                    switch (statement)
                    {
                        case Assign assign:
                            {
                                var newVar = new Var(assign.Dst.Class, assign.Dst.Reg, assign.Dst.Version) { Bits = assign.Dst.Bits, Type = assign.Dst.Type };
                                var newAssign = new Assign(newVar, Apply(assign.Value)) { Addr = assign.Addr, Block = blockCopy };
                                newVar.Def = newAssign;
                                replacements[assign.Dst] = new VarRef(newVar);
                                blockCopy.Stmts.Add(newAssign);
                                break;
                            }
                        case ExprStmt exprStmt:
                            blockCopy.Stmts.Add(new ExprStmt(Apply(exprStmt.Value)) { Addr = exprStmt.Addr, Block = blockCopy });
                            break;
                        case Return returnStmt:
                            {
                                var newReturn = new Return { Addr = returnStmt.Addr, Block = blockCopy, Value = returnStmt.Value is null ? null : Apply(returnStmt.Value) };
                                blockCopy.Stmts.Add(newReturn);
                                break;
                            }
                    }
                }
                switch (predecessor.Term)
                {
                    case Jump jump when jump.Target == block: jump.Target = blockCopy; break;
                    case CondJump conditionalJump:
                        if (conditionalJump.IfTrue == block) conditionalJump.IfTrue = blockCopy;
                        if (conditionalJump.IfFalse == block) conditionalJump.IfFalse = blockCopy;
                        break;
                    case SwitchJump switchJump:
                        for (int i = 0; i < switchJump.Cases.Count; i++) if (switchJump.Cases[i] == block) switchJump.Cases[i] = blockCopy;
                        if (switchJump.Default == block) switchJump.Default = blockCopy;
                        break;
                    default: continue;
                }
                function.Blocks.Add(blockCopy);
                anyChanged = true;
            }
            if (anyChanged)
            {
                CfgEdit.Relink(function);
                if (block.Preds.Count == 0) function.Blocks.Remove(block);
            }
        }
        if (anyChanged)
        {
            CfgEdit.Relink(function);
            for (int i = 0; i < function.Blocks.Count; i++) function.Blocks[i].Index = i;
        }
        return anyChanged;
    }

    public static void EliminatePhis(IrFunction function)
    {
        foreach (var block in function.Blocks.ToList())
        {
            if (block.Phis.Count == 0) continue;
            var phis = block.Phis.ToList();
            block.Phis.Clear();
            foreach (var pred in block.Preds.ToList())
            {
                var copies = new List<(Var Dst, Expr Src)>();
                foreach (var phi in phis)
                {
                    if (!phi.Inputs.TryGetValue(pred, out var input)) continue;
                    if (input is VarRef varRef && varRef.Var == phi.Dst) continue;
                    if (input is Undef) continue;
                    copies.Add((phi.Dst, input));
                }
                if (copies.Count == 0) continue;

                Block target = pred;
                if (pred.Succs.Count > 1 && !Cfg.IsUnwindOnly(pred, block))
                {
                    var edge = new Block(block.Addr) { Index = function.Blocks.Count };
                    var jump = new Jump(block) { Block = edge };
                    edge.Stmts.Add(jump);
                    function.Blocks.Add(edge);
                    switch (pred.Term)
                    {
                        case CondJump conditionalJump:
                            if (conditionalJump.IfTrue == block) conditionalJump.IfTrue = edge; else conditionalJump.IfFalse = edge;
                            break;
                        case SwitchJump switchJump:
                            for (int i = 0; i < switchJump.Cases.Count; i++) if (switchJump.Cases[i] == block) switchJump.Cases[i] = edge;
                            if (switchJump.Default == block) switchJump.Default = edge;
                            break;
                    }
                    target = edge;
                    CfgEdit.Relink(function);
                }
                int insertIndex = target.Stmts.Count - 1;
                foreach (var statement in Sequentialize(copies, target)) target.Stmts.Insert(insertIndex++, statement);
            }
        }
        for (int i = 0; i < function.Blocks.Count; i++) function.Blocks[i].Index = i;
    }

    private static List<Stmt> Sequentialize(List<(Var Dst, Expr Src)> copies, Block block)
    {
        var result = new List<Stmt>();
        var pending = new List<(Var Dst, Expr Src)>(copies);
        while (pending.Count > 0)
        {
            DecompileBudget.Check();
            int ready = pending.FindIndex(c => !pending.Any(o => !ReferenceEquals(o.Dst, c.Dst) && Reads(o.Src, c.Dst)));
            if (ready >= 0)
            {
                var copy = pending[ready];
                result.Add(new Assign(copy.Dst, copy.Src) { Block = block, Addr = block.Term?.Addr ?? 0 });
                copy.Dst.Def ??= result[^1];
                pending.RemoveAt(ready);
                continue;
            }

            var first = pending[0];
            var temp = Il2CppLowering.NewTemp(first.Dst.Type);
            temp.Bits = first.Dst.Bits;
            result.Add(new Assign(temp, new VarRef(first.Dst)) { Block = block });
            for (int i = 0; i < pending.Count; i++)
                pending[i] = (pending[i].Dst, ExprUtil.Map(pending[i].Src, n => n is VarRef varRef && varRef.Var == first.Dst ? new VarRef(temp) : n));
        }
        return result;
    }

    private static bool Reads(Expr expression, Var variable)
    {
        bool found = false;
        ExprUtil.Visit(expression, node => { if (node is VarRef varRef && varRef.Var == variable) found = true; });
        return found;
    }

    public static void MergeConditions(IrFunction function)
    {
        bool changed = true;
        int guard = 0;
        while (changed && guard++ < 10000)
        {
            DecompileBudget.CheckNow();
            changed = false;
            CfgEdit.Relink(function);
            foreach (var block in function.Blocks.ToList())
            {
                if (block.Term is not CondJump conditionalJump) continue;
                var condition = conditionalJump.Cond;

                var falseBlock = conditionalJump.IfFalse;
                if (falseBlock != block && IsConditionOnly(falseBlock) && falseBlock.Term is CondJump falseJump)
                {
                    if (falseJump.IfTrue == conditionalJump.IfTrue) { Replace(function, block, new CondJump(Simplify.Fold(new BoolOr(condition, falseJump.Cond)), conditionalJump.IfTrue, falseJump.IfFalse), falseBlock); changed = true; break; }
                    if (falseJump.IfFalse == conditionalJump.IfTrue) { Replace(function, block, new CondJump(Simplify.Fold(new BoolOr(condition, Simplify.Fold(new BoolNot(falseJump.Cond)))), conditionalJump.IfTrue, falseJump.IfTrue), falseBlock); changed = true; break; }
                }
                var trueBlock = conditionalJump.IfTrue;
                if (trueBlock != block && IsConditionOnly(trueBlock) && trueBlock.Term is CondJump trueJump)
                {
                    if (trueJump.IfFalse == conditionalJump.IfFalse) { Replace(function, block, new CondJump(Simplify.Fold(new BoolAnd(condition, trueJump.Cond)), trueJump.IfTrue, conditionalJump.IfFalse), trueBlock); changed = true; break; }
                    if (trueJump.IfTrue == conditionalJump.IfFalse) { Replace(function, block, new CondJump(Simplify.Fold(new BoolAnd(condition, Simplify.Fold(new BoolNot(trueJump.Cond)))), trueJump.IfFalse, conditionalJump.IfFalse), trueBlock); changed = true; break; }
                }
            }
        }
        for (int i = 0; i < function.Blocks.Count; i++) function.Blocks[i].Index = i;
    }

    private static bool IsConditionOnly(Block block) => block.Phis.Count == 0 && block.Stmts.Count == 1 && block.Stmts[0] is CondJump && block.Preds.Count == 1;

    private static void Replace(IrFunction function, Block block, CondJump merged, Block removed)
    {
        merged.Addr = block.Term!.Addr;
        merged.Block = block;
        block.Stmts[^1] = merged;
        function.Blocks.Remove(removed);
        CfgEdit.Relink(function);
    }

    public static void Inline(IrFunction function)
    {
        for (int round = 0; round < 4; round++)
        {
            var defs = new Dictionary<Var, int>();
            var uses = new Dictionary<Var, int>();
            foreach (var block in function.Blocks)
                foreach (var statement in block.Stmts)
                {
                    foreach (var variable in statement.Defs()) defs[variable] = defs.GetValueOrDefault(variable) + 1;
                    foreach (var operand in statement.Operands()) ExprUtil.CountVars(operand, uses);
                }

            bool changed = false;
            foreach (var inlineBlock in function.Blocks) changed |= InlineBlock(inlineBlock, defs, uses);
            if (!changed) break;
        }
    }

    private sealed class Pending
    {
        public required Var Var { get; init; }
        public required Assign Def { get; init; }
        public required bool Ordered { get; init; }
        public bool Effectful { get; init; }
    }

    private static bool InlineBlock(Block block, Dictionary<Var, int> defs, Dictionary<Var, int> uses)
    {
        bool changed = false;
        var pending = new List<Pending>();

        for (int index = 0; index < block.Stmts.Count; index++)
        {
            var statement = block.Stmts[index];

            var usedInOrder = new List<Pending>();
            bool effectSeen = false;
            var disqualified = new HashSet<Pending>();
            foreach (var operand in statement.Operands())
            {
                ExprUtil.Visit(operand, node =>
                {
                    if (node is VarRef varRef)
                    {
                        var candidate = pending.FirstOrDefault(x => x.Var == varRef.Var);
                        if (candidate is not null)
                        {
                            usedInOrder.Add(candidate);
                            if (candidate.Ordered && effectSeen) disqualified.Add(candidate);
                        }
                    }
                    else if (node is CallExpr or NewObject or NewWithCtor or NewValue or NewArray or BoxOf or IsInstOf) effectSeen = true;
                });
            }

            var chosen = new HashSet<Pending>(usedInOrder.Where(p => !p.Ordered));
            var orderedPending = pending.Where(p => p.Ordered).ToList();
            var orderedUsed = usedInOrder.Where(p => p.Ordered && !disqualified.Contains(p)).ToList();
            int take = 0;
            for (int k = orderedPending.Count - 1; k >= 0; k--)
            {
                if (!orderedUsed.Contains(orderedPending[k])) break;
                take++;
            }
            if (take > 0)
            {
                var suffix = orderedPending.Skip(orderedPending.Count - take).ToList();
                var sequence = orderedUsed.Where(suffix.Contains).ToList();
                bool inOrder = sequence.Count == suffix.Count && sequence.Zip(suffix).All(t => ReferenceEquals(t.First, t.Second));
                if (inOrder) foreach (var suffixEntry in suffix) chosen.Add(suffixEntry);
                else
                {
                    var last = suffix[^1];
                    if (orderedUsed.Contains(last) && orderedUsed.IndexOf(last) == orderedUsed.Count - 1) chosen.Add(last);
                }
            }

            if (chosen.Count > 0)
            {
                var replacements = chosen.ToDictionary(p => p.Var, p => p.Def.Value);
                statement.MapExprs(e => ExprUtil.Map(e, n => n is VarRef reference && replacements.TryGetValue(reference.Var, out var replacement) ? replacement : n));
                foreach (var inlined in chosen)
                {
                    int definitionIndex = block.Stmts.IndexOf(inlined.Def);
                    block.Stmts.RemoveAt(definitionIndex);
                    if (definitionIndex < index) index--;
                    pending.Remove(inlined);
                }
                changed = true;
            }

            foreach (var variable in statement.Defs())
                if (variable.PhiDef is not null || defs.GetValueOrDefault(variable) > 1)
                    pending.RemoveAll(p => Reads(p.Def.Value, variable));

            bool effectful = statement is StoreStmt or ExprStmt or AsmStmt || (statement is Assign { Value: var callValue } && HasCall(callValue));
            if (effectful) pending.RemoveAll(p => p.Ordered);

            if (statement is Assign assign && assign.Dst.PhiDef is null && defs.GetValueOrDefault(assign.Dst) == 1 && uses.GetValueOrDefault(assign.Dst) == 1 && !IsPinned(assign))
            {
                bool call = HasCall(assign.Value);
                bool reads = ExprUtil.ReadsMemory(assign.Value);
                pending.Add(new Pending { Var = assign.Dst, Def = assign, Ordered = call || reads, Effectful = call });
            }
        }
        return changed;
    }

    private static bool IsPinned(Assign assign) => assign.Dst.Name is not null;

    private static bool HasCall(Expr expression)
    {
        bool found = false;
        ExprUtil.Visit(expression, node => { if (node is CallExpr or NewObject or NewWithCtor or NewValue or NewArray or BoxOf or IsInstOf) found = true; });
        return found;
    }
}
