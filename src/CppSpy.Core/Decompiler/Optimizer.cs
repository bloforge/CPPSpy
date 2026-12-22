namespace CppSpy.Core.Decompiler;

public sealed class Optimizer
{
    private readonly IrFunction _fn;

    public Optimizer(IrFunction function) => _fn = function;

    public void Run()
    {
        for (int round = 0; round < 24; round++)
        {
            DecompileBudget.CheckNow();
            bool changed = FoldAll();
            changed |= Propagate();
            changed |= RemoveDead();
            if (!changed) break;
        }
    }

    private void UpdateFloatWidths()
    {
        for (int pass = 0; pass < 3; pass++)
        {
            bool again = false;
            foreach (var block in _fn.Blocks)
            {
                foreach (var phi in block.Phis)
                {
                    if (phi.Dst.Class != RegClass.Float) continue;
                    int phiWidth = phi.Inputs.Values.Select(i => i is VarRef inputReference ? inputReference.Var.Bits : i.Bits).DefaultIfEmpty(64).Max();
                    if (phi.Dst.Bits != phiWidth) { phi.Dst.Bits = phiWidth; again = true; }
                }
                foreach (var s in block.Stmts)
                {
                    if (s is not Assign { Dst.Class: RegClass.Float } assign) continue;
                    int assignWidth = assign.Value is VarRef sourceReference ? sourceReference.Var.Bits : assign.Value is Trunc truncate ? truncate.Width : assign.Value.Bits;
                    if (assignWidth is 32 or 64 or 128 && assign.Dst.Bits != assignWidth) { assign.Dst.Bits = assignWidth; again = true; }
                }
            }
            if (!again) break;
        }
    }

    private bool ScalarizePacks()
    {
        var map = new Dictionary<Var, Pack>();
        foreach (var block in _fn.Blocks)
        {
            for (int i = 0; i < block.Stmts.Count; i++)
            {
                if (block.Stmts[i] is not Assign { Value: Pack packValue, Dst: { Class: RegClass.Float or RegClass.Int } dst } packAssign || packAssign.Dst.PhiDef is not null || packAssign.Dst.IsMutable) continue;
                if (packValue.Lanes.All(l => l is VarRef)) { map[dst] = packValue; continue; }
                var vars = new List<Expr>();
                var replacements = new List<Stmt>();
                for (int k = 0; k < packValue.Lanes.Count; k++)
                {
                    if (packValue.Lanes[k] is VarRef or FConst) { vars.Add(packValue.Lanes[k]); continue; }
                    var replacementVar = new Var(RegClass.Float, dst.Reg, 10_000 + dst.Version * 8 + k) { Bits = 32 };
                    var assign = new Assign(replacementVar, packValue.Lanes[k]) { Addr = packAssign.Addr, Block = block };
                    replacementVar.Def = assign;
                    replacements.Add(assign);
                    vars.Add(new VarRef(replacementVar));
                }
                map[dst] = new Pack(vars);
                block.Stmts.RemoveAt(i);
                block.Stmts.InsertRange(i, replacements);
                i += replacements.Count - 1;
            }
        }

        foreach (var phiBlock in _fn.Blocks)
        {
            if (phiBlock.Phis.Count == 0) continue;
            foreach (var phi in phiBlock.Phis.ToList())
            {
                if (phi.Dst.Class is not (RegClass.Float or RegClass.Int) || phi.Dst.IsMutable || map.ContainsKey(phi.Dst)) continue;

                int lanes = 0;
                bool ok = true, any = false;
                foreach (var (_, phiInput) in phi.Inputs)
                {
                    if (phiInput is VarRef selfReference && selfReference.Var == phi.Dst) continue;
                    Pack? candidatePack = phiInput as Pack ?? (phiInput is VarRef mappedVariable && map.TryGetValue(mappedVariable.Var, out var mappedPack) ? mappedPack : null);
                    if (candidatePack is not null) { lanes = Math.Max(lanes, candidatePack.Lanes.Count); any = true; continue; }
                    if (phiInput is Undef) continue;
                    if (IsScalarFloat(phiInput)) continue;
                    ok = false;
                    break;
                }
                if (!ok || !any || lanes < 1) continue;
                var laneVars = new List<Var>();
                var newPhis = new List<PhiNode>();
                for (int k = 0; k < lanes; k++)
                {
                    var laneVariable = new Var(RegClass.Float, phi.Dst.Reg, 20_000 + phi.Dst.Version * 8 + k) { Bits = 32 };
                    laneVars.Add(laneVariable);
                    newPhis.Add(new PhiNode(laneVariable, phi.Arch));
                }
                map[phi.Dst] = new Pack(laneVars.Select(v => (Expr)new VarRef(v)).ToList());
                foreach (var (predecessor, incoming) in phi.Inputs)
                {
                    for (int k = 0; k < lanes; k++)
                    {
                        Expr laneIn;
                        if (incoming is VarRef selfInput && selfInput.Var == phi.Dst) laneIn = new VarRef(laneVars[k]);
                        else if (incoming is Pack inputPack) laneIn = k < inputPack.Lanes.Count ? inputPack.Lanes[k] : new FConst(0, false);
                        else if (incoming is VarRef variableInput && map.TryGetValue(variableInput.Var, out var variablePack)) laneIn = k < variablePack.Lanes.Count ? variablePack.Lanes[k] : new FConst(0, false);
                        else if (incoming is Undef) laneIn = new Undef();
                        else laneIn = k == 0 ? incoming : new FConst(0, false);
                        newPhis[k].Inputs[predecessor] = laneIn;
                    }
                }
                phiBlock.Phis.Remove(phi);
                phiBlock.Phis.AddRange(newPhis);
            }
        }
        if (map.Count == 0) return false;
        Expr Apply(Expr expression) => ExprUtil.Map(expression, n => n is VarRef reference && map.TryGetValue(reference.Var, out var pack) ? pack : n);
        foreach (var applyBlock in _fn.Blocks)
        {
            foreach (var statement in applyBlock.Stmts) statement.MapExprs(Apply);
            foreach (var phi in applyBlock.Phis)
                foreach (var pred in phi.Inputs.Keys.ToList()) phi.Inputs[pred] = Apply(phi.Inputs[pred]);
        }
        return true;
    }

    private static int _flagPhiId;

    private static bool WideFloatLoad(Expr expression) => expression switch
    {
        Load { IsFloat: true, Bytes: 8 or 16 } => true,
        Select { IfTrue: var trueValue, IfFalse: var falseValue } => WideFloatLoad(trueValue) && WideFloatLoad(falseValue) && SplitWide(trueValue)?.Bits == SplitWide(falseValue)?.Bits,
        _ => false,
    };

    private static Expr? SplitWide(Expr expression)
    {
        switch (expression)
        {
            case Load { IsFloat: true, Bytes: 8 or 16 } load:
                {
                    var lanes = new List<Expr>();
                    for (int k = 0; k < load.Bytes / 4; k++) lanes.Add(new Load(k == 0 ? load.Addr : new Bin(BinOp.Add, load.Addr, new Const(4 * k), 64), 4, false, true));
                    return new Pack(lanes);
                }
            case Select { IfTrue: var trueValue, IfFalse: var falseValue } selectExpression when SplitWide(trueValue) is Pack truePack && SplitWide(falseValue) is Pack falsePack && truePack.Lanes.Count == falsePack.Lanes.Count:
                return new Pack(truePack.Lanes.Select((l, i) => (Expr)new Select(selectExpression.Cond, l, falsePack.Lanes[i])).ToList());
            default: return null;
        }
    }

    private bool SplitVectorLoads()
    {
        var candidates = new Dictionary<Var, Assign>();
        foreach (var block in _fn.Blocks)
            foreach (var candidateStatement in block.Stmts)
                if (candidateStatement is Assign { Dst: { Class: RegClass.Float, IsMutable: false, PhiDef: null } destination, Value: var valueExpression } candidateAssign && WideFloatLoad(valueExpression)) candidates[destination] = candidateAssign;
        if (candidates.Count == 0) return false;

        var laneUsed = new HashSet<Var>();
        var bad = new HashSet<Var>();
        void Check(Expr expression)
        {
            if (expression is Lane { Vec: VarRef laneVar } && candidates.ContainsKey(laneVar.Var)) { laneUsed.Add(laneVar.Var); return; }
            if (expression is Trunc { Width: 32 or 64, A: VarRef truncVar } && candidates.ContainsKey(truncVar.Var)) { laneUsed.Add(truncVar.Var); return; }
            if (expression is VarRef reference && candidates.ContainsKey(reference.Var)) { bad.Add(reference.Var); return; }
            int count = expression.ChildCount;
            for (int i = 0; i < count; i++) Check(expression.Child(i));
        }
        Action<Expr> check = Check;
        foreach (var checkBlock in _fn.Blocks)
        {
            foreach (var checkStatement in checkBlock.Stmts)
            {
                if (checkStatement is StoreStmt { Value: VarRef storedVariable } store && candidates.ContainsKey(storedVariable.Var)) { Check(store.Address); continue; }
                checkStatement.EachOperand(check);
            }
            foreach (var phi in checkBlock.Phis) foreach (var input in phi.Inputs.Values) Check(input);
        }

        bool changed = false;
        foreach (var (variable, assign) in candidates)
        {
            if (!laneUsed.Contains(variable) || bad.Contains(variable)) continue;
            assign.Value = SplitWide(assign.Value)!;
            changed = true;
        }
        return changed;
    }

    private static bool IsScalarFloat(Expr expression) => expression switch
    {
        FConst { IsDouble: false } => true,
        StructPart { IsDouble: false } => true,
        FBin { IsDouble: false } or FUn { IsDouble: false } => true,
        VarRef { Var.Class: RegClass.Float } floatVariable => floatVariable.Var.Bits == 32,
        VarRef variableReference => variableReference.Var.Type.Kind == CsKind.Float,
        Trunc { Width: 32 } => true,
        _ => false,
    };

    private bool SplitFlagPhis()
    {
        bool changed = false;
        foreach (var block in _fn.Blocks)
        {
            if (!block.Phis.Any(phi => phi.Dst.Class == RegClass.Flags)) continue;
            foreach (var phi in block.Phis.ToList())
            {
                if (phi.Dst.Class != RegClass.Flags) continue;

                int mentions = 0, viaCc = 0, viaPhi = 0;
                var ccs = new HashSet<Cc>();
                void Count(Expr expression) => ExprUtil.Visit(expression, node =>
                {
                    if (node is VarRef reference && reference.Var == phi.Dst) mentions++;
                    else if (node is CcOf { Flags: VarRef flagsReference } conditionOf && flagsReference.Var == phi.Dst) { viaCc++; ccs.Add(conditionOf.Cc); }
                });
                foreach (var otherBlock in _fn.Blocks)
                {
                    foreach (var statement in otherBlock.Stmts) foreach (var operand in statement.Operands()) Count(operand);
                    foreach (var other in otherBlock.Phis)
                        foreach (var input in other.Inputs.Values)
                        {
                            if (other.Dst.Class == RegClass.Flags && input is VarRef { Var: var inputVariable } && inputVariable == phi.Dst) { viaPhi++; mentions++; continue; }
                            Count(input);
                        }
                }
                if (ccs.Count == 0 || mentions != viaCc + viaPhi) continue;

                foreach (var conditionCode in ccs)
                {
                    var boolVariable = new Var(RegClass.Int, -8000 - Interlocked.Increment(ref _flagPhiId), 1) { Bits = 64, Type = CsType.Bool };
                    var newPhi = new PhiNode(boolVariable, phi.Arch);
                    foreach (var (predecessor, phiInput2) in phi.Inputs)
                        newPhi.Inputs[predecessor] = phiInput2 is Undef ? new Undef() : phiInput2 is VarRef selfPhiReference && selfPhiReference.Var == phi.Dst ? new VarRef(boolVariable) : Simplify.Fold(new CcOf(conditionCode, phiInput2));
                    block.Phis.Add(newPhi);
                    Expr Rewrite(Expr sourceExpression) => ExprUtil.Map(sourceExpression, n => n is CcOf { Flags: VarRef rewriteReference } rewriteCondition && rewriteReference.Var == phi.Dst && rewriteCondition.Cc == conditionCode ? new VarRef(boolVariable) : n);
                    foreach (var rewriteBlock in _fn.Blocks)
                    {
                        foreach (var rewriteStatement in rewriteBlock.Stmts) rewriteStatement.MapExprs(Rewrite);
                        foreach (var other in rewriteBlock.Phis)
                            if (other != newPhi) foreach (var rewritePredecessor in other.Inputs.Keys.ToList()) other.Inputs[rewritePredecessor] = Rewrite(other.Inputs[rewritePredecessor]);
                    }
                }
                changed = true;
            }
        }
        return changed;
    }

    public bool FoldAll()
    {
        UpdateFloatWidths();
        bool changed = SplitVectorLoads();
        changed |= ScalarizePacks();
        changed |= SplitFlagPhis();
        foreach (var block in _fn.Blocks)
        {
            foreach (var statement in block.Stmts)
            {
                statement.MapExprs(expression =>
                {
                    var folded = Simplify.Fold(expression);
                    if (!ReferenceEquals(folded, expression) && !folded.Equals(expression)) changed = true;
                    return folded;
                });
            }
        }
        return changed;
    }

    public static bool IsTrivial(Expr expression, int depth = 0) => expression switch
    {
        Const or FConst or StackAddr or StaticBase or NullConst or StringLit or ClassOf or MethodInfoOf or MethodSpecOf or FieldInfoOf or TypeObjOf or BoolConst => true,
        VarRef or Undef => true,
        StructPart structPart => IsTrivial(structPart.Struct, depth + 1),
        Pack pack => depth < 2 && pack.Lanes.All(l => IsTrivial(l, depth + 1)),
        Lane lane => IsTrivial(lane.Vec, depth + 1),
        Trunc truncate => depth < 2 && IsTrivial(truncate.A, depth + 1),
        Ext extend => depth < 2 && IsTrivial(extend.A, depth + 1),
        FlagsSub flagsSub => IsTrivial(flagsSub.A, depth + 1) && IsTrivial(flagsSub.B, depth + 1),
        FlagsAdd flagsAdd => IsTrivial(flagsAdd.A, depth + 1) && IsTrivial(flagsAdd.B, depth + 1),
        FlagsTest flagsTest => IsTrivial(flagsTest.A, depth + 1) && IsTrivial(flagsTest.B, depth + 1),
        FlagsFloat flagsFloat => IsTrivial(flagsFloat.A, depth + 1) && IsTrivial(flagsFloat.B, depth + 1),
        FlagsConst => true,
        FlagsSelect flagsSelect => IsTrivial(flagsSelect.Cond, depth + 1) && IsTrivial(flagsSelect.IfTrue, depth + 1) && IsTrivial(flagsSelect.IfFalse, depth + 1),
        CcOf conditionOf => IsTrivial(conditionOf.Flags, depth + 1),
        Cmp compare => IsTrivial(compare.A, depth + 1) && IsTrivial(compare.B, depth + 1),
        _ => false,
    };

    private bool Propagate()
    {
        var substitutions = new Dictionary<Var, Expr>();

        foreach (var block in _fn.Blocks)
        {
            foreach (var statement in block.Stmts)
            {
                if (statement is Assign assign && !assign.Dst.IsArch && !assign.Dst.IsMutable && IsTrivial(assign.Value) && !(assign.Value is VarRef variableReference && variableReference.Var == assign.Dst))
                {
                    substitutions[assign.Dst] = assign.Value;
                }
            }
            foreach (var phi in block.Phis)
            {
                Expr? only = null;
                bool same = true;
                foreach (var (_, input) in phi.Inputs)
                {
                    if (input is VarRef inputVariable && inputVariable.Var == phi.Dst) continue;
                    var resolved = Resolve(input, substitutions);
                    if (resolved is Undef) continue;
                    if (only is null) only = resolved;
                    else if (!only.Equals(resolved)) { same = false; break; }
                }
                if (same && only is not null && IsTrivial(only)) substitutions[phi.Dst] = only;
            }
        }
        if (substitutions.Count == 0) return false;

        var resolvedMap = new Dictionary<Var, Expr>();
        foreach (var (variable, entryValue) in substitutions) resolvedMap[variable] = Resolve(entryValue, substitutions);

        Expr Apply(Expr expression) => ExprUtil.Map(expression, n => n is VarRef reference && resolvedMap.TryGetValue(reference.Var, out var replacement) ? replacement : n);

        foreach (var applyBlock in _fn.Blocks)
        {
            foreach (var applyStatement in applyBlock.Stmts) applyStatement.MapExprs(Apply);
            foreach (var phi in applyBlock.Phis)
                foreach (var pred in phi.Inputs.Keys.ToList())
                    phi.Inputs[pred] = Apply(phi.Inputs[pred]);
        }
        return true;
    }

    private static Expr Resolve(Expr expression, Dictionary<Var, Expr> substitutions)
    {
        if (expression.ChildCount == 0 && (expression is not VarRef start || !substitutions.ContainsKey(start.Var))) return expression;
        for (int i = 0; i < 64; i++)
        {
            var next = ExprUtil.Map(expression, n => n is VarRef reference && substitutions.TryGetValue(reference.Var, out var replacement) ? replacement : n);
            if (next.Equals(expression)) return next;
            expression = next;
        }
        return expression;
    }

    public Dictionary<Var, int> CountUses()
    {
        var counts = new Dictionary<Var, int>();
        Action<Expr> count = operand => ExprUtil.CountVars(operand, counts);
        foreach (var block in _fn.Blocks)
        {
            foreach (var statement in block.Stmts)
                statement.EachOperand(count);
            foreach (var phi in block.Phis)
                foreach (var input in phi.Inputs.Values) count(input);
        }
        return counts;
    }

    private bool RemoveDead()
    {
        int round = ++_fn.OptimizerRound;
        var work = new Stack<Var>();
        Dictionary<Var, List<Assign>>? mutableAssigns = null;

        Var Touch(Var variable)
        {
            if (variable.Round == round) return variable;
            variable.Round = round;
            variable.Live = false;
            variable.RoundAssign = null;
            variable.RoundPhi = null;
            return variable;
        }

        Action<Expr> mark = null!;
        mark = expression =>
        {
            if (expression is VarRef reference)
            {
                var variable = Touch(reference.Var);
                if (variable.Live) return;
                variable.Live = true;
                work.Push(variable);
                return;
            }
            DecompileBudget.Check();
            int count = expression.ChildCount;
            for (int i = 0; i < count; i++) mark(expression.Child(i));
        };

        foreach (var block in _fn.Blocks)
        {
            foreach (var phi in block.Phis) Touch(phi.Dst).RoundPhi = phi;
            foreach (var statement in block.Stmts)
            {
                if (statement is not Assign assign)
                {
                    statement.EachOperand(mark);
                    continue;
                }
                if (assign.Dst.IsMutable)
                {
                    mutableAssigns ??= new Dictionary<Var, List<Assign>>();
                    if (!mutableAssigns.TryGetValue(assign.Dst, out var list)) mutableAssigns[assign.Dst] = list = new List<Assign>();
                    list.Add(assign);
                }
                else Touch(assign.Dst).RoundAssign = assign;
                if (HasEffects(assign.Value)) mark(assign.Value);
            }
        }
        while (work.Count > 0)
        {
            DecompileBudget.Check();
            var variable = work.Pop();
            if (mutableAssigns is not null && mutableAssigns.TryGetValue(variable, out var many)) foreach (var extraAssign in many) mark(extraAssign.Value);
            else if (variable.RoundAssign is { } definition) mark(definition.Value);
            else if (variable.RoundPhi is { } phi) foreach (var input in phi.Inputs.Values) mark(input);
        }

        bool IsLive(Var variable) => variable.Round == round && variable.Live;
        bool changed = false;
        foreach (var cleanupBlock in _fn.Blocks)
        {
            changed |= cleanupBlock.Stmts.RemoveAll(statement => statement is Assign dead && !IsLive(dead.Dst) && !HasEffects(dead.Value)) > 0;
            foreach (var current in cleanupBlock.Stmts)
            {
                if (current is CallStmt call) changed |= call.Outputs.RemoveAll(output => !IsLive(output)) > 0;
                else if (current is AsmStmt asm) changed |= asm.Writes.RemoveAll(written => !IsLive(written)) > 0;
            }
            changed |= cleanupBlock.Phis.RemoveAll(phi => !IsLive(phi.Dst)) > 0;
        }
        return changed;
    }

    private static bool HasEffects(Expr expression) => ExprUtil.Any(expression, node => node is CallExpr or NewObject or NewArray or BoxOf);
}
