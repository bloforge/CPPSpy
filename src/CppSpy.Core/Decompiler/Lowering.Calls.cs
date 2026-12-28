using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    private static int _tempId;

    internal static Var NewTemp(CsType type)
    {
        int id = Interlocked.Increment(ref _tempId);
        return new Var(RegClass.Int, -5000 - id, 1) { Type = type };
    }

    private static (MethodInfo Method, GenericMethodInfo? Generic)? ManagedAt(LoweringContext context, ulong address)
    {
        var program = context.P;
        if (MethodLifter.ResolveUniqueMethod(program.MethodsByAddress, address) is { } methodIndex)
            return (program.Methods[methodIndex], null);

        if (!program.GenericMethodsByAddress.TryGetValue(address, out var variants) || variants.Count != 1)
            return null;

        var genericMethod = variants[0];
        if (program.MethodsByAddress.TryGetValue(address, out var mappedMethods)
            && mappedMethods.Any(index => index != genericMethod.MethodDefIndex))
            return null;

        return (program.Methods[genericMethod.MethodDefIndex], genericMethod);
    }

    private static string? ImportAt(LoweringContext context, ulong address)
    {
        var function = context.Image.FunctionAt(address);
        if (function is { IsPlt: true } && function.Addr == address) return function.Name.EndsWith("@plt", StringComparison.Ordinal) ? function.Name[..^4] : function.Name;
        foreach (var nativeImport in context.Image.Imports)
            if (nativeImport.PltAddr == address) return nativeImport.Name;
        return null;
    }

    public static void ResolveDirectCalls(LoweringContext context)
    {
        var order = new Cfg(context.Fn).Rpo;
        foreach (var block in order)
        {
            int guard = 0;
            while (guard++ < 100000)
            {
                DecompileBudget.Check();
                int i = block.Stmts.FindIndex(st => st is CallStmt { Resolved: false, Target: DirectTarget });
                if (i < 0) break;
                var c = (CallStmt)block.Stmts[i];
                ResolveDirect(context, block, i, c, ((DirectTarget)c.Target).Address);
            }
        }
    }

    private static void ResolveDirect(LoweringContext context, Block block, int index, CallStmt callStatement, ulong address)
    {
        var env = context.Env;
        ulong terminal = env.Roles.Terminal(address);

        var managed = ManagedAt(context, address) ?? ManagedAt(context, terminal);
        if (managed is { } mg)
        {
            var generic = mg.Generic;
            var signature = context.Model.Sig(mg.Method.Index, generic);
            var slots = context.Model.AssignArguments(signature);

            int infoReg = context.Model.ArgumentRegisterCount(slots);
            if (infoReg < 8 && infoReg < callStatement.RegArgs.Count && See(callStatement.RegArgs[infoReg]) is MethodSpecOf ms
                && env.GenericOf(ms.SpecIndex) is { } specific && specific.MethodDefIndex == mg.Method.Index
                && (specific.MethodArgs.Length > 0 || specific.ClassArgs.Length > 0))
            {
                generic = specific;
                signature = context.Model.Sig(mg.Method.Index, generic);
                slots = context.Model.AssignArguments(signature);
            }
            var args = BuildArgs(context, callStatement, signature, slots);
            var call = new CallExpr(new ManagedTarget(mg.Method.Index, generic?.SpecIndex ?? -1), args, ReturnBits(context, signature));
            FinishCall(context, block, index, callStatement, call, signature.Return);
            return;
        }

        var role = env.Roles.Lookup(address) ?? env.Roles.Lookup(terminal);
        if (ImportAt(context, address) is null && LowerNativeHelper(context, block, callStatement, role)) return;
        if (role is not null && LowerRuntimeCall(context, block, index, callStatement, role)) return;

        if (role is null && (ImportAt(context, address) ?? ImportAt(context, terminal)) is { } library && LowerMathCall(context, block, callStatement, library)) return;

        if (IsWriteBarrier(context, block, callStatement))
        {
            RemoveCall(context, block, callStatement);
            return;
        }

        if (role is null && ImportAt(context, address) is null && IsArrayStoreCheck(context, block, callStatement))
        {
            RemoveCall(context, block, callStatement);
            return;
        }

        string? import = ImportAt(context, address) ?? ImportAt(context, terminal);
        CallTarget target = import is not null ? new NativeTarget(import) : role is not null ? new NativeTarget(role.Name) : new DirectTarget(address);
        var guessed = GuessArgs(context, callStatement);
        FinishCall(context, block, index, callStatement, new CallExpr(target, guessed), null);
    }

    private static bool IsWriteBarrier(LoweringContext context, Block block, CallStmt callStatement)
    {
        int at = block.Stmts.IndexOf(callStatement);
        if (at <= 0 || callStatement.RegArgs.Count < 2) return false;

        int prev = at - 1;
        while (prev > 0 && block.Stmts[prev] is Assign) prev--;
        if (block.Stmts[prev] is not StoreStmt { Bytes: 8, IsFloat: false } st) return false;
        if (!SameAddress(See(st.Address), See(callStatement.RegArgs[0]))) return false;
        var arg1 = See(callStatement.RegArgs[1]);

        return SameValue(See(st.Value), arg1) || arg1 is Undef;
    }

    private static bool IsArrayStoreCheck(LoweringContext context, Block block, CallStmt callStatement)
    {
        if (callStatement.RegArgs.Count < 2) return false;
        if (See(callStatement.RegArgs[1]) is not Load { Bytes: 8, Addr: var a1 }) return false;
        var decomposition = Decompose(a1);
        if (decomposition.Terms.Count != 1 || decomposition.Terms[0].Coeff != 1 || decomposition.Terms[0].Expr is not Load { Bytes: 8, Addr: var arrayExpr }) return false;
        int at = block.Stmts.IndexOf(callStatement);
        for (int i = at + 1; i < block.Stmts.Count && i < at + 14; i++)
        {
            if (block.Stmts[i] is CallStmt) break;
            if (block.Stmts[i] is StoreStmt storeStatement && Decompose(storeStatement.Address).Terms.Any(t => See(t.Expr).Equals(See(arrayExpr)))) return true;
        }
        return false;
    }

    private static bool SameAddress(Expr left, Expr right)
    {
        if (left.Equals(right)) return true;
        var leftDecomposition = Decompose(left); var rightDecomposition = Decompose(right);
        if (leftDecomposition.Constant != rightDecomposition.Constant || leftDecomposition.Terms.Count != rightDecomposition.Terms.Count) return false;
        return leftDecomposition.Terms.All(t => rightDecomposition.Terms.Any(u => u.Coeff == t.Coeff && u.Expr.Equals(t.Expr)));
    }

    private static bool SameValue(Expr a, Expr b) => a.Equals(b);

    private static int ReturnBits(LoweringContext context, MethodSig signature) => signature.Return.Code switch
    {
        Et.R4 => 32,
        Et.R8 => 64,
        Et.Void => 0,
        _ => 64,
    };

    private static List<Expr> BuildArgs(LoweringContext context, CallStmt callStatement, MethodSig signature, IReadOnlyList<ArgSlot> slots)
    {
        var args = new List<Expr>();
        Expr Reg(int register) => register < 8 && register < callStatement.RegArgs.Count ? callStatement.RegArgs[register] : new Undef();
        Expr Vec(int vectorRegister) => 8 + vectorRegister < callStatement.RegArgs.Count && vectorRegister < 8 ? callStatement.RegArgs[8 + vectorRegister] : new Undef();

        foreach (var slot in slots)
        {
            switch (slot.Loc)
            {
                case IntRegLoc ir when slot.IsThis && (Reg(ir.Reg) is Undef || IsStaleResult(context, Reg(ir.Reg))) && context.ParamVars.Count > 0 && !context.Sig.IsStatic
                                      && context.Model.IsSubclassOf(context.Sig.DeclaringType, signature.DeclaringType):
                    args.Add(new VarRef(context.ParamVars[0]));
                    break;
                case IntRegLoc ir: args.Add(Reg(ir.Reg)); break;
                case FloatRegLoc fr: args.Add(slot.Type.Code == Et.R4 ? Scalar32(Vec(fr.Reg)) : Vec(fr.Reg)); break;
                case IndirectLoc ind: args.Add(Reg(ind.Reg)); break;
                case HfaLoc h:
                    {
                        var parts = new List<Expr>();
                        for (int k = 0; k < h.Count; k++) parts.Add(h.IsDouble ? Vec(h.FirstReg + k) : Scalar32(Vec(h.FirstReg + k)));
                        args.Add(CollapseStruct(new MakeStruct(context.Model.ToCs(slot.Type), parts)));
                        break;
                    }
                case IntPairLoc pl:
                    {
                        var parts = new List<Expr>();
                        for (int k = 0; k < pl.Count; k++) parts.Add(Reg(pl.FirstReg + k));
                        args.Add(new MakeStruct(context.Model.ToCs(slot.Type), parts));
                        break;
                    }
                case StackLoc sl:
                    args.Add(TakeStackArgument(context, callStatement, sl.Offset, slot.Type));
                    break;
                default:
                    args.Add(new Undef());
                    break;
            }
        }
        return args;
    }

    private static Expr Scalar32(Expr vec) => vec is Undef ? vec : Simplify.Fold(new Lane(vec, 0));

    private static bool IsStaleResult(LoweringContext context, Expr expression)
    {
        switch (See(expression))
        {
            case ClassOf or TypeObjOf or MethodInfoOf or MethodSpecOf or FieldInfoOf or FConst: return true;
            case Const { Value: not 0 }: return true;
            case CallExpr { Target: ManagedTarget mt }:
                {
                    var ret = context.Model.Sig(mt.MethodIndex).Return;
                    return ret.Code is not (Et.Class or Et.String or Et.Object or Et.SzArray or Et.Array or Et.GenericInst);
                }
        }
        return expression is VarRef { Var.Def: Assign { Value: CallExpr { Target: ManagedTarget mt2 } } } && context.Model.Sig(mt2.MethodIndex).Return.Code is not (Et.Class or Et.String or Et.Object or Et.SzArray or Et.Array or Et.GenericInst);
    }

    private static Expr TakeStackArgument(LoweringContext context, CallStmt callStatement, int offset, TypeRef type)
    {
        if (callStatement.Block is not { } b) return new Undef();
        int at = b.Stmts.IndexOf(callStatement);
        long target = callStatement.StackBase + offset;
        for (int i = at - 1; i >= 0; i--)
        {
            var statement = b.Stmts[i];
            if (statement is CallStmt) break;
            if (statement is StoreStmt { Address: var addr } st && Simplify.Fold(addr) is StackAddr stackAddress && stackAddress.Offset == target)
            {
                b.Stmts.RemoveAt(i);
                return st.Value;
            }
        }
        context.Notes.Add("a stack-passed argument could not be located");
        return new Undef();
    }

    internal static Expr CollapseStruct(MakeStruct ms)
    {
        if (ms.Parts.Count > 0 && ms.Parts[0] is StructPart { Index: 0 } first)
        {
            bool same = true;
            for (int i = 0; i < ms.Parts.Count && same; i++)
                same = ms.Parts[i] is StructPart sp && sp.Index == i && sp.Struct.Equals(first.Struct);
            if (same) return first.Struct;
        }
        return ms;
    }

    private static List<Expr> GuessArgs(LoweringContext context, CallStmt callStatement)
    {
        int node = 0;
        for (int i = 0; i < 8 && i < callStatement.RegArgs.Count; i++)
            if (IsRealArgument(context, callStatement.RegArgs[i])) node = i + 1;
        return callStatement.RegArgs.Take(node).ToList();
    }

    private static bool IsRealArgument(LoweringContext context, Expr expression)
    {
        switch (expression)
        {
            case Undef: return false;
            case VarRef { Var: var variable }:
                if (context.ParamVars.Contains(variable)) return true;
                if (variable.IsEntry) return false;
                if (variable.Def is CallStmt) return false;
                return true;
            default: return true;
        }
    }

    private static void FinishCall(LoweringContext context, Block callBlock, int index, CallStmt callStatement, CallExpr call, TypeRef? returnType)
    {
        var outputs = callStatement.Outputs;
        Var? Out(RegClass cls, int reg) => outputs.FirstOrDefault(o => o.Class == cls && o.Reg == reg);
        var kind = returnType is null ? Il2CppModel.PassKind.Int : context.Model.Classify(returnType, out _, out _);
        TypeLayout? layout = null;
        if (returnType is not null) context.Model.Classify(returnType, out _, out layout);

        var replacement = new List<Stmt>();
        var keep = new HashSet<Var>();

        if (returnType is null)
        {
            var x0 = Out(RegClass.Int, 0);
            if (x0 is not null) { replacement.Add(new Assign(x0, call) { Addr = callStatement.Addr, Block = callBlock }); keep.Add(x0); }
            else replacement.Add(new ExprStmt(call) { Addr = callStatement.Addr, Block = callBlock });
        }
        else switch (kind)
            {
                case Il2CppModel.PassKind.Void:
                    replacement.Add(new ExprStmt(call) { Addr = callStatement.Addr, Block = callBlock });
                    break;
                case Il2CppModel.PassKind.Float or Il2CppModel.PassKind.Double:
                    {
                        var v0 = Out(RegClass.Float, 0);
                        if (v0 is not null) { v0.Bits = kind == Il2CppModel.PassKind.Float ? 32 : 64; replacement.Add(new Assign(v0, call) { Addr = callStatement.Addr, Block = callBlock }); keep.Add(v0); }
                        else replacement.Add(new ExprStmt(call) { Addr = callStatement.Addr, Block = callBlock });
                        break;
                    }
                case Il2CppModel.PassKind.Hfa:
                    {
                        var temporary = NewTemp(context.Model.ToCs(returnType));
                        replacement.Add(new Assign(temporary, call) { Addr = callStatement.Addr, Block = callBlock });
                        for (int k = 0; k < layout!.HfaCount; k++)
                        {
                            var vk = Out(RegClass.Float, k);
                            if (vk is null) continue;
                            vk.Bits = layout.HfaDouble ? 64 : 32;
                            replacement.Add(new Assign(vk, new StructPart(new VarRef(temporary), k, layout.HfaDouble)) { Addr = callStatement.Addr, Block = callBlock });
                            keep.Add(vk);
                        }
                        break;
                    }
                case Il2CppModel.PassKind.SmallStruct:
                    {
                        var integerTemporary = NewTemp(context.Model.ToCs(returnType));
                        replacement.Add(new Assign(integerTemporary, call) { Addr = callStatement.Addr, Block = callBlock });
                        for (int k = 0; k < 2; k++)
                        {
                            var xk = Out(RegClass.Int, k);
                            if (xk is null) continue;
                            replacement.Add(new Assign(xk, new StructPart(new VarRef(integerTemporary), k, false)) { Addr = callStatement.Addr, Block = callBlock });
                            keep.Add(xk);
                        }
                        break;
                    }
                case Il2CppModel.PassKind.LargeStruct:
                    {
                        var sret = callStatement.RegArgs.Count > 16 ? Simplify.Fold(See(callStatement.RegArgs[16])) : null;
                        var local = sret is StackAddr sa ? LocalFor(context, sa.Offset, returnType!) : null;
                        if (local is not null) replacement.Add(new Assign(local.Var, call) { Addr = callStatement.Addr, Block = callBlock });
                        else replacement.Add(new ExprStmt(call) { Addr = callStatement.Addr, Block = callBlock });
                        break;
                    }
                default:
                    {
                        var x0 = Out(RegClass.Int, 0);
                        if (x0 is not null) { replacement.Add(new Assign(x0, call) { Addr = callStatement.Addr, Block = callBlock }); keep.Add(x0); }
                        else replacement.Add(new ExprStmt(call) { Addr = callStatement.Addr, Block = callBlock });
                        break;
                    }
            }

        var junk = outputs.Where(o => !keep.Contains(o)).ToList();
        if (junk.Count > 0)
        {
            var dead = junk.ToHashSet();
            foreach (var block in context.Fn.Blocks)
            {
                foreach (var statement in block.Stmts) if (!ReferenceEquals(statement, callStatement)) statement.MapExprs(e => ExprUtil.Map(e, n => n is VarRef vr && dead.Contains(vr.Var) ? new Undef() : n));
                foreach (var phi in block.Phis)
                    foreach (var predecessor in phi.Inputs.Keys.ToList())
                        phi.Inputs[predecessor] = ExprUtil.Map(phi.Inputs[predecessor], n => n is VarRef vr && dead.Contains(vr.Var) ? new Undef() : n);
            }
        }

        foreach (var replacementStatement in replacement) if (replacementStatement is Assign a && a.Dst.Name != "local") a.Dst.Def = a;
        int at = callBlock.Stmts.IndexOf(callStatement);
        callBlock.Stmts.RemoveAt(at);
        callBlock.Stmts.InsertRange(at, replacement);
    }

    internal static Expr ClassArgument(LoweringContext context, Expr argument) =>
        See(argument) is CallExpr { Target: DirectTarget, Args: [Const { Value: var slot }] } && context.Env.Slots.TryGetValue((ulong)slot, out var usage) && usage.Kind == Il2CppProgram.UsageKind.TypeInfo
            ? new ClassOf(usage.Index)
            : argument;

    private static bool LowerRuntimeCall(LoweringContext context, Block block, int index, CallStmt callStatement, RoleInfo role)
    {
        Expr RawArg(int i) => i < callStatement.RegArgs.Count ? callStatement.RegArgs[i] : new Undef();
        Var? X0() => callStatement.Outputs.FirstOrDefault(o => o.Class == RegClass.Int && o.Reg == 0);

        switch (role.Role)
        {
            case RuntimeRole.ObjectNew when RuntimeClass(context, RawArg(0)) is { } cls:
                {
                    var x0 = X0();
                    var type = context.P.TypeTable.Get(cls.TypeIndex);
                    var value = new NewObject(cls.TypeIndex);
                    ReplaceWith(context, block, callStatement, x0 is null ? new ExprStmt(value) : new Assign(x0, value), keepOthers: x0 is null ? null : x0, callStatement.Outputs);
                    if (x0 is not null) context.Types[x0] = context.Model.ToCs(type);
                    return true;
                }
            case RuntimeRole.ClassInit:
                RemoveCall(context, block, callStatement);
                return true;
            case RuntimeRole.WriteBarrier:
                RemoveCall(context, block, callStatement);
                return true;
            case RuntimeRole.Throw:
                {
                    int at = block.Stmts.IndexOf(callStatement);
                    var throwStatement = new ThrowStmt(callStatement.RegArgs.Count > 0 ? callStatement.RegArgs[0] : new Undef()) { Addr = callStatement.Addr, Block = block };
                    block.Stmts.RemoveRange(at, block.Stmts.Count - at);
                    block.Stmts.Add(throwStatement);
                    CfgEdit.Relink(context.Fn);
                    return true;
                }
            case RuntimeRole.Box when RuntimeClass(context, RawArg(0)) is { } boxCls:
                {
                    var x0 = X0();
                    var type = context.P.TypeTable.Get(boxCls.TypeIndex);
                    var size = context.Model.SizeOf(type, out _, out _);
                    bool isFloat = type.Code is Et.R4 or Et.R8;
                    bool signed = type.Code is Et.I1 or Et.I2 or Et.I4 or Et.I8;
                    Expr data = new Load(callStatement.RegArgs.Count > 1 ? callStatement.RegArgs[1] : new Undef(), Math.Max(1, Math.Min(size, 8)), signed, isFloat);
                    var value = new BoxOf(boxCls.TypeIndex, data);
                    ReplaceWith(context, block, callStatement, x0 is null ? new ExprStmt(value) : new Assign(x0, value), keepOthers: x0, callStatement.Outputs);
                    return true;
                }
            case RuntimeRole.Unbox:
                {
                    var x0 = X0();
                    var value = new BoxedData(callStatement.RegArgs.Count > 0 ? callStatement.RegArgs[0] : new Undef());
                    ReplaceWith(context, block, callStatement, x0 is null ? new ExprStmt(value) : new Assign(x0, value), keepOthers: x0, callStatement.Outputs);
                    return true;
                }
            case RuntimeRole.ArrayNew when RuntimeClass(context, RawArg(0)) is { } arrCls:
                {
                    var x0 = X0();
                    var arrType = context.P.TypeTable.Get(arrCls.TypeIndex);
                    var value = new NewArray(arrCls.TypeIndex, callStatement.RegArgs.Count > 1 ? callStatement.RegArgs[1] : new Const(0));
                    ReplaceWith(context, block, callStatement, x0 is null ? new ExprStmt(value) : new Assign(x0, value), keepOthers: x0, callStatement.Outputs);
                    if (x0 is not null) context.Types[x0] = context.Model.ToCs(arrType);
                    return true;
                }
        }
        return false;
    }

    private static void RemoveCall(LoweringContext context, Block block, CallStmt callStatement)
    {
        var dead = callStatement.Outputs.ToHashSet();
        block.Stmts.Remove(callStatement);
        ReplaceUses(context, dead, new Undef());
    }

    private static void ReplaceWith(LoweringContext context, Block block, CallStmt callStatement, Stmt replacement, Var? keepOthers, IEnumerable<Var> outputs)
    {
        replacement.Addr = callStatement.Addr;
        replacement.Block = block;
        if (replacement is Assign a) a.Dst.Def = a;
        int at = block.Stmts.IndexOf(callStatement);
        block.Stmts[at] = replacement;
        var dead = outputs.Where(o => !ReferenceEquals(o, keepOthers)).ToHashSet();
        ReplaceUses(context, dead, new Undef());
    }

    private static void ReplaceUses(LoweringContext context, HashSet<Var> vars, Expr replacement)
    {
        if (vars.Count == 0) return;
        Expr Apply(Expr expression) => ExprUtil.Map(expression, n => n is VarRef vr && vars.Contains(vr.Var) ? replacement : n);
        foreach (var block in context.Fn.Blocks)
        {
            foreach (var statement in block.Stmts) statement.MapExprs(Apply);
            foreach (var phi in block.Phis)
                foreach (var predecessor in phi.Inputs.Keys.ToList()) phi.Inputs[predecessor] = Apply(phi.Inputs[predecessor]);
        }
    }

    public static bool LowerFieldAddressArguments(LoweringContext context)
    {
        bool changed = false;
        foreach (var block in context.Fn.Blocks)
            foreach (var statement in block.Stmts)
            {
                bool rewritten = false;
                statement.MapExprs(e => ExprUtil.Map(e, n => n is CallExpr call ? RewriteMemberAddresses(context, RewriteFieldAddresses(context, call, ref rewritten), ref rewritten) : n));
                changed |= rewritten;
            }
        return changed;
    }

    private static Expr RewriteMemberAddresses(LoweringContext context, Expr expression, ref bool changed)
    {
        if (expression is not CallExpr callExpression) return expression;
        var kinds = FrameArguments(context, callExpression);
        List<Expr>? arguments = null;
        for (int k = 0; k < kinds.Length; k++)
        {
            if (kinds[k] is not { ByValue: false } info || callExpression.Args[k] is AddrOf or StackAddr or Const) continue;
            var parameterType = Unref(info.Type);
            int size = context.Model.SizeOf(parameterType, out _, out bool known);
            if (!known || size <= 0 || MemberAt(context, Decompose(callExpression.Args[k]), size) is not { } member) continue;
            if (!SameStorage(TypeOf(context, member), StorageOf(context, parameterType))) continue;
            arguments ??= callExpression.Args.ToList();
            arguments[k] = new AddrOf(member);
        }
        if (arguments is null) return callExpression;
        changed = true;
        return callExpression with { Args = arguments };
    }

    private static Expr? MemberAt(LoweringContext context, AddressTerms terms, int size)
    {
        if (terms.Terms is [{ Expr: StaticBase, Coeff: 1 }])
            return LowerAccess(context, terms, size, false, false, isStore: false, allowPack: false) is { } member and (StaticFieldAccess or FieldAccess) ? member : null;
        if (terms.Terms.Count is < 1 or > 2 || terms.Constant < 0x20) return null;
        if (terms.Terms.FirstOrDefault(t => t.Coeff == 1 && IsObjectLike(TypeOf(context, t.Expr))).Expr is not { } receiver) return null;
        if (TypeOf(context, receiver) is not { Kind: CsKind.Ref, Ref: { Code: Et.SzArray, Element: { } element } }) return null;
        if (context.Model.SizeOf(element, out _, out _) != size) return null;
        var lowered = LowerAccess(context, terms, size, element.Code is Et.R4 or Et.R8, false, isStore: false, allowPack: false);
        return lowered is ArrayElem elementAccess && ReferenceEquals(elementAccess.Array, receiver) ? elementAccess : null;
    }

    internal static bool SameStorage(CsType field, CsType parameter)
    {
        if (field.Ref is { } fieldRef && parameter.Ref is { } parameterRef)
            return fieldRef.TypeDef >= 0 ? fieldRef.TypeDef == parameterRef.TypeDef : fieldRef.Code == parameterRef.Code && parameterRef.TypeDef < 0;
        return field.Ref is null && parameter.Ref is null && field.IsKnown && field == parameter;
    }

    private static readonly byte[] PrimitiveCodes = [Et.Boolean, Et.Char, Et.I1, Et.U1, Et.I2, Et.U2, Et.I4, Et.U4, Et.I8, Et.U8, Et.R4, Et.R8, Et.I, Et.U];

    private static CsType StorageOf(LoweringContext context, TypeRef type)
    {
        if (type.Code == Et.ValueType && type.TypeDef >= 0 && type.TypeDef < context.P.Types.Length && context.P.Types[type.TypeDef] is { Namespace: "System" } info)
            foreach (byte code in PrimitiveCodes)
                if (CppNames.ElementName(code) == info.Name) return context.Model.ToCs(new TypeRef { Code = code });
        return context.Model.ToCs(type);
    }
}
