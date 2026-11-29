using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    private sealed class InductionVar
    {
        public required PhiNode Phi { get; init; }
        public required long Init { get; init; }
        public required long Step { get; init; }
    }

    private static int _inductionId;

    private static InductionVar? ParseInduction(PhiNode phi, List<Block> back)
    {
        long? init = null, step = null;
        foreach (var (pred, input) in phi.Inputs)
        {
            if (back.Contains(pred))
            {
                long? s = StepOf(input, phi.Dst);
                if (s is null || (step is not null && step != s)) return null;
                step = s;
            }
            else
            {
                if (Peel(input) is not Const c || (init is not null && init != c.Value)) return null;
                init = c.Value;
            }
        }
        if (init is null || step is null || step == 0) return null;
        return new InductionVar { Phi = phi, Init = init.Value, Step = step.Value };
    }

    private static long? StepOf(Expr input, Var self)
    {
        input = StripWidthConversions(input);
        if (input is VarRef { Var.Def: Assign a }) input = StripWidthConversions(a.Value);
        if (input is Bin { Op: BinOp.Add, B: Const c } add && StripWidthConversions(add.A) is VarRef r && r.Var == self) return c.Value;
        if (input is Bin { Op: BinOp.Sub, B: Const c2 } sub && StripWidthConversions(sub.A) is VarRef r2 && r2.Var == self) return -c2.Value;
        return null;
    }

    public static bool NormalizeInductionVars(LoweringContext context)
    {
        var function = context.Fn;
        bool any = false;
        var cfg = new Cfg(function);
        foreach (var header in function.Blocks.ToList())
        {
            if (header.Phis.Count == 0) continue;
            var back = header.Preds.Where(p => cfg.Dominates(header, p)).ToList();
            if (back.Count == 0) continue;
            var inductionVars = new List<InductionVar>();
            foreach (var phi in header.Phis)
                if (phi.Dst.Class == RegClass.Int && ParseInduction(phi, back) is { } iv) inductionVars.Add(iv);
            if (inductionVars.Count == 0) continue;

            var replace = new Dictionary<Var, Expr>();
            foreach (var inductionVar in inductionVars)
            {
                if (inductionVar.Init == 0 && inductionVars.Count(o => o.Init == 0 && o.Step == inductionVar.Step) <= 1 && Math.Abs(inductionVar.Step) == 1) continue;

                var counter = inductionVars.FirstOrDefault(o => o != inductionVar && o.Init == 0 && Math.Abs(o.Step) == 1 && inductionVar.Step % o.Step == 0 && !replace.ContainsKey(o.Phi.Dst));
                Expr baseExpr;
                long factor;
                if (counter is not null) { baseExpr = new VarRef(counter.Phi.Dst); factor = inductionVar.Step / counter.Step; }
                else if (inductionVar.Init != 0 && Math.Abs(inductionVar.Step) == 1)
                {
                    var iv = new Var(RegClass.Int, -9000 - Interlocked.Increment(ref _inductionId), 1) { Bits = 64 };
                    var newPhi = new PhiNode(iv, inductionVar.Phi.Arch);
                    foreach (var (pred, input) in inductionVar.Phi.Inputs)
                        newPhi.Inputs[pred] = back.Contains(pred) ? new Bin(BinOp.Add, new VarRef(iv), new Const(inductionVar.Step), 64) : new Const(0);
                    header.Phis.Add(newPhi);
                    baseExpr = new VarRef(iv);
                    factor = 1;
                }
                else continue;
                Expr value = factor == 1 ? baseExpr : new Bin(BinOp.Mul, baseExpr, new Const(factor), 64);
                if (inductionVar.Init != 0) value = new Bin(BinOp.Add, value, new Const(inductionVar.Init), 64);
                replace[inductionVar.Phi.Dst] = value;
            }
            if (replace.Count == 0) continue;

            Expr Apply(Expr expression) => ExprUtil.Map(expression, n => n is VarRef r && replace.TryGetValue(r.Var, out var rep) ? rep : n);
            foreach (var block in function.Blocks)
            {
                foreach (var statement in block.Stmts) statement.MapExprs(Apply);
                foreach (var phi in block.Phis)
                {
                    if (replace.ContainsKey(phi.Dst)) continue;
                    foreach (var predecessorBlock in phi.Inputs.Keys.ToList()) phi.Inputs[predecessorBlock] = Apply(phi.Inputs[predecessorBlock]);
                }
            }
            any = true;
        }
        return any;
    }
}
