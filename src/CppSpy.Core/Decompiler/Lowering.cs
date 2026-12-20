using System.Buffers.Binary;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public sealed class DecompilerEnvironment
{
    public Il2CppProgram Program { get; }
    public Il2CppModel Model { get; }
    public BinaryImage Image { get; }
    public RuntimeRoles Roles { get; }
    public NoReturnOracle NoReturn { get; }

    public Dictionary<int, GenericMethodInfo> GenericBySpec { get; } = new();

    public int FindMethod(int typeDef, string name)
    {
        if (typeDef < 0 || typeDef >= Program.Meta.Types.Length) return -1;
        var td = Program.Meta.Types[typeDef];
        for (int k = 0; k < td.MethodCount; k++)
        {
            int mi = td.MethodStart + k;
            if (mi >= 0 && mi < Program.Methods.Length && Program.Methods[mi].Name == name) return mi;
        }
        return -1;
    }

    public GenericMethodInfo? GenericOf(int specIndex) => specIndex < 0 ? null : GenericBySpec.TryGetValue(specIndex, out var genericMethod) ? genericMethod : Program.Spec(specIndex);

    public Dictionary<ulong, (Il2CppProgram.UsageKind Kind, int Index)> Slots { get; } = new();

    public ClassLayoutInfo Class { get; set; } = ClassLayoutInfo.Default;

    public DecompilerEnvironment(Il2CppProgram program)
    {
        Program = program;
        Image = program.Image;
        Model = new Il2CppModel(program);
        Roles = new RuntimeRoles(Image);
        Class = ClassLayoutProbe.Detect(Image);
        NoReturn = new NoReturnOracle(Image, Roles);
        foreach (var genericMethod in program.GenericMethods) GenericBySpec[genericMethod.SpecIndex] = genericMethod;
        foreach (var (addr, kind, index) in program.UsageSlots()) Slots[addr] = (kind, index);
    }

    public string StringLiteral(int index) => Program.Meta.GetStringLiteral(index);
}

public sealed record ClassLayoutInfo(int StaticFields, int CctorFinished, int VtableStart)
{
    public static readonly ClassLayoutInfo Default = new(0xB8, 0xE0, 0x138);
}

public sealed class LoweringContext
{
    public required DecompilerEnvironment Env { get; init; }
    public required IrFunction Fn { get; init; }
    public required MethodInfo Method { get; init; }
    public required MethodSig Sig { get; init; }
    public GenericMethodInfo? Generic { get; init; }

    public bool IsNative { get; init; }
    public List<ArgSlot> Args { get; set; } = new();
    public Dictionary<Var, CsType> Types { get; } = new();
    public List<string> Notes { get; } = new();

    public Il2CppModel Model => Env.Model;
    public Il2CppProgram P => Env.Program;
    public BinaryImage Image => Env.Image;

    public List<Var> ParamVars { get; } = new();

    public List<StackLocal> Locals { get; } = new();
}

public static partial class Il2CppLowering
{
    public static bool FoldConstantLoads(LoweringContext context)
    {
        bool changed = false;
        var env = context.Env;
        Expr Rewrite(Expr expression)
        {
            if (expression is not Load { Addr: Const address } load) return expression;
            ulong a = (ulong)address.Value;
            if (load.Bytes == 8 && !load.IsFloat)
            {
                if (env.Image.Relocations.TryGet(a, out ulong target)) { changed = true; return new Const((long)target); }
                if (env.Slots.TryGetValue(a, out var slot))
                {
                    changed = true;
                    return UsageExpr(env, slot.Kind, slot.Index);
                }
            }
            if (ReadOnlyConstant(env.Image, a, load) is { } folded) { changed = true; return folded; }
            return expression;
        }
        foreach (var block in context.Fn.Blocks)
            foreach (var statement in block.Stmts)
                statement.MapExprs(e => ExprUtil.Map(e, Rewrite));
        return changed;
    }

    private static Expr UsageExpr(DecompilerEnvironment env, Il2CppProgram.UsageKind kind, int index) => kind switch
    {
        Il2CppProgram.UsageKind.TypeInfo => new ClassOf(index),
        Il2CppProgram.UsageKind.Type => new TypeObjOf(index),
        Il2CppProgram.UsageKind.MethodDef => new MethodInfoOf(index),
        Il2CppProgram.UsageKind.MethodRef => new MethodSpecOf(index),
        Il2CppProgram.UsageKind.FieldInfo => new FieldInfoOf(index),
        Il2CppProgram.UsageKind.StringLiteral => new StringLit(env.StringLiteral(index)),
        _ => new Const(0),
    };

    private static Expr? ReadOnlyConstant(BinaryImage image, ulong address, Load load)
    {
        if (load.Bytes is not (1 or 2 or 4 or 8)) return null;
        var section = image.SectionAt(address);
        if (section is null || section.Flags.Contains('W') || section.IsExec || !section.HasFileData) return null;
        if (image.Relocations.TryGet(address, out _)) return null;
        if (image.ReadAt(address, load.Bytes) is not { } mem || mem.Length < load.Bytes) return null;
        var span = mem.Span;
        if (load.IsFloat)
        {
            if (load.Bytes == 4) return new FConst(BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(span)), false);
            if (load.Bytes == 8) return new FConst(BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(span)), true);
            return null;
        }
        long raw = load.Bytes switch
        {
            1 => load.Signed ? (sbyte)span[0] : span[0],
            2 => load.Signed ? BinaryPrimitives.ReadInt16LittleEndian(span) : BinaryPrimitives.ReadUInt16LittleEndian(span),
            4 => load.Signed ? BinaryPrimitives.ReadInt32LittleEndian(span) : BinaryPrimitives.ReadUInt32LittleEndian(span),
            _ => BinaryPrimitives.ReadInt64LittleEndian(span),
        };
        return new Const(raw);
    }

    public static bool RemoveGuards(LoweringContext context)
    {
        var function = context.Fn;
        bool any = false;
        bool changed = true;
        while (changed)
        {
            DecompileBudget.CheckNow();
            changed = false;
            foreach (var block in function.Blocks.ToList())
            {
                if (block.Term is not CondJump conditionalJump) continue;
                Block? keep = null;
                if (IsRedundantTest(conditionalJump))
                {
                    CfgEdit.SetTerminator(function, block, new Jump(conditionalJump.IfTrue));
                    changed = any = true;
                    continue;
                }
                bool implicitThrow = false;
                if (IsInitGuard(context, conditionalJump, out keep) || IsClassInitGuard(context, conditionalJump, out keep) || (implicitThrow = IsImplicitThrow(context, conditionalJump, out keep)))
                {
                    if (implicitThrow) RemoveOrphanedCheckHelpers(context, conditionalJump.Cond);
                    CfgEdit.SetTerminator(function, block, new Jump(keep!));
                    changed = any = true;
                }
            }
            if (changed) CfgEdit.PruneUnreachable(function);
        }
        return any;
    }

    public static bool RemoveRedundantTests(LoweringContext context)
    {
        bool any = false, changed = true;
        while (changed)
        {
            DecompileBudget.CheckNow();
            changed = false;
            foreach (var block in context.Fn.Blocks.ToList())
            {
                if (block.Term is not CondJump conditionalJump || !IsRedundantTest(conditionalJump)) continue;
                CfgEdit.SetTerminator(context.Fn, block, new Jump(conditionalJump.IfTrue));
                changed = any = true;
            }
            if (changed) CfgEdit.PruneUnreachable(context.Fn);
        }
        return any;
    }

    private static bool IsRedundantTest(CondJump conditionalJump)
    {
        Block t = conditionalJump.IfTrue, f = conditionalJump.IfFalse;
        if (t == f || t.Phis.Count != 0 || f.Phis.Count != 0 || t.Stmts.Count != 1 || f.Stmts.Count != 1 || t.Preds.Count != 1 || f.Preds.Count != 1) return false;
        if (t.Term is not CondJump tc || f.Term is not CondJump fc) return false;
        if (tc.IfTrue == fc.IfTrue && tc.IfFalse == fc.IfFalse && tc.Cond.Equals(fc.Cond)) return true;
        if (tc.IfTrue == fc.IfFalse && tc.IfFalse == fc.IfTrue && tc.Cond.Equals(Simplify.Fold(new BoolNot(fc.Cond)))) return true;
        return false;
    }

    private static bool IsInitGuard(LoweringContext context, CondJump conditionalJump, out Block? keep)
    {
        keep = null;
        foreach (var (guarded, other) in new[] { (conditionalJump.IfFalse, conditionalJump.IfTrue), (conditionalJump.IfTrue, conditionalJump.IfFalse) })
        {
            if (guarded.Preds.Count != 1 || guarded.Term is not Jump j || j.Target != other) continue;
            var flag = FlagAddress(See(conditionalJump.Cond));
            if (flag is null) continue;
            bool setsFlag = false, onlyCalls = true;
            foreach (var statement in guarded.Stmts.Take(guarded.Stmts.Count - 1))
            {
                if (statement is StoreStmt { Address: Const a, Value: Const { Value: 1 } } && (ulong)a.Value == flag) setsFlag = true;
                else if (statement is CallStmt { Target: DirectTarget } or Assign or ExprStmt or StoreStmt { Address: StackAddr }) { }
                else onlyCalls = false;
            }
            if (setsFlag && onlyCalls) { keep = other; return true; }
        }
        return false;
    }

    private static ulong? FlagAddress(Expr cond)
    {
        ulong? found = null;
        ExprUtil.Visit(cond, n => { if (n is Load { Addr: Const a, Bytes: 1 }) found = (ulong)a.Value; });
        return found;
    }

    private static bool IsClassInitGuard(LoweringContext context, CondJump conditionalJump, out Block? keep)
    {
        keep = null;
        foreach (var (guarded, other) in new[] { (conditionalJump.IfFalse, conditionalJump.IfTrue), (conditionalJump.IfTrue, conditionalJump.IfFalse) })
        {
            if (guarded.Preds.Count != 1 || guarded.Term is not Jump j || j.Target != other) continue;
            var body = guarded.Stmts.Take(guarded.Stmts.Count - 1).ToList();
            if (body.Count != 1 || body[0] is not CallStmt { Target: DirectTarget directTarget } call) continue;
            bool isClassInit = context.Env.Roles.RoleOf(directTarget.Address) == RuntimeRole.ClassInit;

            Expr? arg0 = call.RegArgs.Count > 0 ? See(call.RegArgs[0]) : null;
            bool testsClass = false;
            ExprUtil.Visit(See(conditionalJump.Cond), node =>
            {
                if (node is Load { Addr: Bin { Op: BinOp.Add, A: var baseExpr, B: Const } } && arg0 is not null && baseExpr.Equals(arg0)) testsClass = true;
                if (node is Load { Addr: var plain } && arg0 is not null && plain.Equals(arg0)) testsClass = true;
            });
            if (isClassInit || testsClass) { keep = other; return true; }
        }
        return false;
    }

    private static bool IsImplicitThrow(LoweringContext context, CondJump conditionalJump, out Block? keep)
    {
        keep = null;
        foreach (var (thrower, other) in new[] { (conditionalJump.IfTrue, conditionalJump.IfFalse), (conditionalJump.IfFalse, conditionalJump.IfTrue) })
        {
            if (!IsImplicitThrowBlock(context, thrower)) continue;
            if (IsImplicitThrowBlock(context, other)) continue;
            keep = other;
            return true;
        }
        return false;
    }

    private static bool IsImplicitThrowBlock(LoweringContext context, Block block)
    {
        var body = block.Stmts.Where(s => s is not Terminator).ToList();
        if (body.Count == 0 || block.Term is not Unreachable) return false;
        if (!body.All(s => s is CallStmt { Target: DirectTarget })) return false;
        if (body[^1] is not CallStmt { NoReturn: true, Target: DirectTarget directTarget }) return false;

        foreach (var statement in body)
        {
            ulong a = ((DirectTarget)((CallStmt)statement).Target).Address;
            if (ManagedAt(context, a) is not null || ManagedAt(context, context.Env.Roles.Terminal(a)) is not null) return false;
            if (context.Env.Roles.RoleOf(a) is RuntimeRole.ObjectNew or RuntimeRole.Box) return false;
        }

        if (body.Count == 1) return context.Env.Roles.RoleOf(directTarget.Address) != RuntimeRole.Throw;

        return true;
    }

    private static void RemoveOrphanedCheckHelpers(LoweringContext context, Expr condition)
    {
        var vars = new HashSet<Var>();
        ExprUtil.Visit(condition, n => { if (n is VarRef r) vars.Add(r.Var); });
        foreach (var variable in vars)
        {
            if (variable.Def is not CallStmt { Target: DirectTarget directTarget, Block: { } cb } cs) continue;
            if (ManagedAt(context, directTarget.Address) is not null || context.Env.Roles.RoleOf(directTarget.Address) != RuntimeRole.None) continue;
            int uses = 0;
            foreach (var block in context.Fn.Blocks)
            {
                foreach (var statement in block.Stmts) foreach (var operand in statement.Operands()) ExprUtil.Visit(operand, n => { if (n is VarRef r && r.Var == variable) uses++; });
                foreach (var phi in block.Phis) foreach (var input in phi.Inputs.Values) ExprUtil.Visit(input, n => { if (n is VarRef r && r.Var == variable) uses++; });
            }
            if (uses <= 1) cb.Stmts.Remove(cs);
        }
    }
}
