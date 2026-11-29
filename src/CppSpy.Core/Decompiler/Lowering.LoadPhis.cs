namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    public static bool SplitLoadPhis(LoweringContext context)
    {
        bool changed = false;
        foreach (var phiBlock in context.Fn.Blocks)
        {
            foreach (var phi in phiBlock.Phis.ToList())
            {
                if (phi.Dst.Class != RegClass.Int || phi.Inputs.Count < 2) continue;
                if (!phi.Inputs.Values.All(i => Peel(i) is Const)) continue;

                var shapes = new List<(int Bytes, bool Signed, bool IsFloat)>();
                int mentions = 0, asAddress = 0;
                void Count(Expr expression) => ExprUtil.Visit(expression, node =>
                {
                    if (node is VarRef r && r.Var == phi.Dst) mentions++;
                    else if (node is Load { Addr: VarRef ar } l && ar.Var == phi.Dst)
                    {
                        asAddress++;
                        var shape = (l.Bytes, l.Signed, l.IsFloat);
                        if (!shapes.Contains(shape)) shapes.Add(shape);
                    }
                });
                foreach (var block in context.Fn.Blocks)
                {
                    foreach (var statement in block.Stmts)
                        foreach (var operand in statement.Operands())
                        {
                            if (statement is CallStmt callStatement && callStatement.RegArgs.Count > 16 && ReferenceEquals(operand, callStatement.RegArgs[16])) continue;
                            Count(operand);
                        }
                    foreach (var other in block.Phis) foreach (var otherInput in other.Inputs.Values) Count(otherInput);
                }
                if (asAddress == 0 || mentions != asAddress || shapes.Count > 2) continue;

                var replacements = new Dictionary<(int, bool, bool), Var>();
                foreach (var shape in shapes)
                {
                    var (bytes, signed, isFloat) = shape;
                    var newVariable = isFloat
                        ? new Var(RegClass.Float, -9500 - Interlocked.Increment(ref _loadPhiId), 1) { Bits = bytes * 8 }
                        : new Var(RegClass.Int, -9500 - Interlocked.Increment(ref _loadPhiId), 1) { Bits = Math.Min(bytes * 8, 64) };
                    var newPhi = new PhiNode(newVariable, phi.Arch);
                    foreach (var (pred, input) in phi.Inputs) newPhi.Inputs[pred] = new Load(Peel(input), bytes, signed, isFloat);
                    phiBlock.Phis.Add(newPhi);
                    replacements[shape] = newVariable;
                }
                Expr Rewrite(Expr e) => ExprUtil.Map(e, n => n is Load { Addr: VarRef ar } l && ar.Var == phi.Dst && replacements.TryGetValue((l.Bytes, l.Signed, l.IsFloat), out var variable) ? new VarRef(variable) : n);
                foreach (var rewriteBlock in context.Fn.Blocks)
                {
                    foreach (var rewriteStatement in rewriteBlock.Stmts) rewriteStatement.MapExprs(Rewrite);
                    foreach (var other in rewriteBlock.Phis)
                        if (!replacements.ContainsValue(other.Dst)) foreach (var predecessorBlock in other.Inputs.Keys.ToList()) other.Inputs[predecessorBlock] = Rewrite(other.Inputs[predecessorBlock]);
                }
                changed = true;
            }
        }
        return changed;
    }

    private static int _loadPhiId;
}
