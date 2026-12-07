namespace CppSpy.Core.Decompiler;

public static class CfgEdit
{
    public static void Relink(IrFunction function)
    {
        foreach (var block in function.Blocks) { block.Preds.Clear(); block.Succs.Clear(); }
        foreach (var sourceBlock in function.Blocks)
            foreach (var successor in Cfg.SuccessorsOf(sourceBlock))
            {
                if (!sourceBlock.Succs.Contains(successor)) sourceBlock.Succs.Add(successor);
                if (!successor.Preds.Contains(sourceBlock)) successor.Preds.Add(sourceBlock);
            }
    }

    public static void SetTerminator(IrFunction function, Block block, Terminator terminator)
    {
        var oldSuccessors = Cfg.SuccessorsOf(block).ToList();
        terminator.Addr = block.Term?.Addr ?? terminator.Addr;
        terminator.Block = block;
        if (block.Term is not null) block.Stmts[^1] = terminator; else block.Stmts.Add(terminator);
        var newSuccessors = Cfg.SuccessorsOf(block).ToHashSet();
        foreach (var successor in oldSuccessors)
            if (!newSuccessors.Contains(successor)) foreach (var phi in successor.Phis) phi.Inputs.Remove(block);
        Relink(function);
    }

    public static bool PruneUnreachable(IrFunction function)
    {
        Relink(function);
        var reachable = new HashSet<Block>();
        var stack = new Stack<Block>();
        stack.Push(function.Entry);
        while (stack.Count > 0)
        {
            DecompileBudget.Check();
            var block = stack.Pop();
            if (!reachable.Add(block)) continue;
            foreach (var successor in block.Succs) stack.Push(successor);
        }
        if (reachable.Count == function.Blocks.Count) return false;
        function.Blocks.RemoveAll(b => !reachable.Contains(b));
        Relink(function);
        foreach (var phiBlock in function.Blocks)
            foreach (var phi in phiBlock.Phis)
                foreach (var dead in phi.Inputs.Keys.Where(k => !phiBlock.Preds.Contains(k)).ToList())
                    phi.Inputs.Remove(dead);
        for (int i = 0; i < function.Blocks.Count; i++) function.Blocks[i].Index = i;
        return true;
    }

    public static bool Simplify(IrFunction function)
    {
        bool anyChanged = false;
        bool changed = true;
        while (changed)
        {
            DecompileBudget.CheckNow();
            changed = false;
            Relink(function);
            foreach (var block in function.Blocks.ToList())
            {
                if (block.Term is not Jump jump) continue;
                var targetBlock = jump.Target;
                if (targetBlock == block || targetBlock == function.Entry || targetBlock.Preds.Count != 1) continue;
                if (block.Unwind is not null || targetBlock.Handler != HandlerKind.None) continue;
                block.Unwind = targetBlock.Unwind;

                foreach (var phi in targetBlock.Phis.ToList())
                {
                    var input = phi.Inputs.Count > 0 ? phi.Inputs.Values.First() : new Undef();
                    var assign = new Assign(phi.Dst, input) { Block = block, Addr = jump.Addr };
                    phi.Dst.PhiDef = null;
                    phi.Dst.Def = assign;
                    block.Stmts.Insert(block.Stmts.Count - 1, assign);
                }
                targetBlock.Phis.Clear();

                block.Stmts.RemoveAt(block.Stmts.Count - 1);
                foreach (var statement in targetBlock.Stmts) { statement.Block = block; block.Stmts.Add(statement); }
                foreach (var successor in Cfg.SuccessorsOf(block).ToList())
                    foreach (var phi in successor.Phis)
                        if (phi.Inputs.Remove(targetBlock, out var inputValue)) phi.Inputs[block] = inputValue;
                function.Blocks.Remove(targetBlock);
                changed = anyChanged = true;
                break;
            }
        }
        if (anyChanged) for (int i = 0; i < function.Blocks.Count; i++) function.Blocks[i].Index = i;
        Relink(function);
        return anyChanged;
    }

    public static bool BypassEmptyBlocks(IrFunction function)
    {
        bool anyChanged = false;
        foreach (var emptyBlock in function.Blocks.ToList())
        {
            if (emptyBlock == function.Entry || emptyBlock.Handler != HandlerKind.None || emptyBlock.Phis.Count > 0 || emptyBlock.Stmts.Count != 1 || emptyBlock.Stmts[0] is not Jump jump || jump.Target == emptyBlock) continue;
            var target = jump.Target;
            if (target.Phis.Count > 0) continue;
            foreach (var predecessor in emptyBlock.Preds.ToList())
            {
                bool ok = true;
                switch (predecessor.Term)
                {
                    case Jump predecessorJump when predecessorJump.Target == emptyBlock: predecessorJump.Target = target; break;
                    case CondJump conditionalJump:
                        if (conditionalJump.IfTrue == emptyBlock) conditionalJump.IfTrue = target;
                        if (conditionalJump.IfFalse == emptyBlock) conditionalJump.IfFalse = target;
                        break;
                    case SwitchJump switchJump:
                        for (int i = 0; i < switchJump.Cases.Count; i++) if (switchJump.Cases[i] == emptyBlock) switchJump.Cases[i] = target;
                        if (switchJump.Default == emptyBlock) switchJump.Default = target;
                        break;
                    default: ok = false; break;
                }
                anyChanged |= ok;
            }
            Relink(function);
        }
        if (anyChanged) PruneUnreachable(function);
        return anyChanged;
    }
}
