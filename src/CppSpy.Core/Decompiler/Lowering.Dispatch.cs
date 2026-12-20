using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    public static bool ResolveInterfaceDispatch(LoweringContext context)
    {
        var function = context.Fn;
        bool any = false;
        bool again = true;
        while (again)
        {
            DecompileBudget.CheckNow();
            again = false;
            var cfg = new Cfg(function);
            foreach (var joinBlock in cfg.Rpo)
            {
                foreach (var phi in joinBlock.Phis.ToList())
                {
                    if (phi.Inputs.Count != 2 || joinBlock.IDom is not { } entry || entry == joinBlock) continue;

                    CallStmt? slow = null;
                    foreach (var (pred, input) in phi.Inputs)
                    {
                        if (input is VarRef { Var.Def: CallStmt { Target: DirectTarget, NoReturn: false } cs } && cs.RegArgs.Count >= 3
                            && See(cs.RegArgs[1]) is ClassOf && See(cs.RegArgs[2]) is Const { Value: >= 0 and < 4096 })
                            slow = cs;
                    }
                    if (slow is null) continue;

                    if (!OnlyLoadedFrom(function, phi.Dst)) continue;

                    var region = new HashSet<Block>();
                    foreach (var block in cfg.Rpo)
                        if (block != entry && block != joinBlock && cfg.Dominates(entry, block) && Reaches(block, joinBlock, cfg, entry)) region.Add(block);
                    if (region.Count == 0 || !region.Contains(slow.Block!)) continue;
                    if (region.Any(b => b.Succs.Any(s => s != joinBlock && !region.Contains(s) && !IsUnwindCoveredByJoin(b, s, joinBlock)))) continue;
                    if (region.SelectMany(b => b.Stmts).Any(s => s is StoreStmt or AsmStmt || (s is CallStmt cs2 && !ReferenceEquals(cs2, slow)))) continue;

                    var obj = slow.RegArgs[0];
                    if (obj is VarRef { Var: var ov } && IsDefinedIn(ov, region)) continue;
                    var interfaceClass = (ClassOf)See(slow.RegArgs[1]);
                    int slot = (int)((Const)See(slow.RegArgs[2])).Value;

                    CfgEdit.SetTerminator(function, entry, new Jump(joinBlock));
                    CfgEdit.PruneUnreachable(function);
                    joinBlock.Phis.Remove(phi);
                    var data = new Assign(phi.Dst, new InterfaceInvokeData(obj, interfaceClass.TypeIndex, slot)) { Block = joinBlock, Addr = joinBlock.Addr };
                    phi.Dst.PhiDef = null;
                    phi.Dst.Def = data;
                    joinBlock.Stmts.Insert(0, data);
                    again = any = true;
                    break;
                }
                if (again) break;
            }
        }
        return any;
    }

    private static bool IsUnwindCoveredByJoin(Block from, Block to, Block join) => Cfg.IsUnwindOnly(from, to) && join.Unwind == to;

    private static bool IsDefinedIn(Var variable, HashSet<Block> blocks) =>
        (variable.Def?.Block is { } db && blocks.Contains(db)) || (variable.PhiDef is { } pd && blocks.Any(b => b.Phis.Contains(pd)));

    private static bool Reaches(Block from, Block target, Cfg cfg, Block within)
    {
        var seen = new HashSet<Block>();
        var stack = new Stack<Block>();
        stack.Push(from);
        while (stack.Count > 0)
        {
            DecompileBudget.Check();
            var block = stack.Pop();
            if (block == target) return true;
            if (!seen.Add(block)) continue;
            foreach (var successor in block.Succs)
                if (successor == target || (successor != within && cfg.Dominates(within, successor))) stack.Push(successor);
        }
        return false;
    }

    private static bool OnlyLoadedFrom(IrFunction function, Var variable)
    {
        bool ok = true;
        int uses = 0;
        void Check(Expr expression)
        {
            ExprUtil.Visit(expression, node =>
            {
                if (node is Load { Addr: var a } && (a is VarRef { Var: var v1 } && v1 == variable || a is Bin { Op: BinOp.Add, A: VarRef { Var: var v2 }, B: Const { Value: 8 } } && v2 == variable))
                    uses++;
            });
        }
        foreach (var block in function.Blocks)
        {
            foreach (var statement in block.Stmts)
                foreach (var operand in statement.Operands())
                {
                    Check(operand);

                    int total = 0;
                    ExprUtil.Visit(operand, n => { if (n is VarRef r && r.Var == variable) total++; });
                    int loads = 0;
                    ExprUtil.Visit(operand, n =>
                    {
                        if (n is Load { Addr: var a } && (a is VarRef { Var: var v1 } && v1 == variable || a is Bin { Op: BinOp.Add, A: VarRef { Var: var v2 }, B: Const { Value: 8 } } && v2 == variable)) loads++;
                    });
                    if (total != loads) ok = false;
                }
            foreach (var phi in block.Phis)
                foreach (var input in phi.Inputs.Values)
                    ExprUtil.Visit(input, n => { if (n is VarRef r && r.Var == variable) ok = false; });
        }
        return ok && uses > 0;
    }
}
