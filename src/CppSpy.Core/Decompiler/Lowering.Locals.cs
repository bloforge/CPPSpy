using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public sealed class StackLocal
{
    public required long Offset { get; init; }
    public required int Size { get; init; }
    public required TypeRef Type { get; init; }
    public required CsType Cs { get; init; }
    public required Var Var { get; init; }
    public bool IsStruct => Cs.Kind == CsKind.Struct;
    public bool IsFloat => Cs.IsFloating;
}

public static partial class Il2CppLowering
{
    private static TypeRef Unref(TypeRef type) => !type.ByRef ? type : new TypeRef
    {
        Code = type.Code,
        ByRef = false,
        Pinned = type.Pinned,
        TypeDef = type.TypeDef,
        Element = type.Element,
        Args = type.Args,
        GenericParam = type.GenericParam,
        Rank = type.Rank,
        GenericDefIsValueType = type.GenericDefIsValueType,
    };

    private static TypeRef ThisType(LoweringContext context, MethodSig signature, GenericMethodInfo? generic) => new()
    {
        Code = context.Model.IsGenericDef(signature.DeclaringType) ? Et.GenericInst : Et.ValueType,
        TypeDef = signature.DeclaringType,
        Args = generic?.ClassArgs ?? Array.Empty<TypeRef>(),
        GenericDefIsValueType = true,
    };

    internal static StackLocal? LocalFor(LoweringContext context, long offset, TypeRef type)
    {
        type = Unref(type);
        int size = context.Model.SizeOf(type, out _, out _);
        if (size <= 0 || size > 1024) return null;
        foreach (var existing in context.Locals)
        {
            if (existing.Offset == offset && existing.Size == size) return existing;
            if (offset < existing.Offset + existing.Size && existing.Offset < offset + size) return null;
        }
        var csType = context.Model.ToCs(type);
        if (!csType.IsKnown) return null;
        Var variable;
        if (csType.IsFloating) variable = new Var(RegClass.Float, -5000 - Interlocked.Increment(ref _tempId), 1) { Bits = size * 8, Type = csType, Name = "local", IsMutable = true };
        else
        {
            variable = NewTemp(csType);
            variable.Bits = csType.Kind == CsKind.Struct ? 64 : Math.Min(size * 8, 64);
            variable.Name = "local";
        }
        variable.IsMutable = true;
        context.Types[variable] = csType;
        var local = new StackLocal { Offset = offset, Size = size, Type = type, Cs = csType, Var = variable };
        context.Locals.Add(local);
        return local;
    }

    private static StackLocal? LocalCovering(LoweringContext context, long offset, int bytes, out int relative)
    {
        foreach (var local in context.Locals)
        {
            if (offset >= local.Offset && offset + bytes <= local.Offset + local.Size) { relative = (int)(offset - local.Offset); return local; }
        }
        relative = 0;
        return null;
    }

    private readonly record struct FrameArg(TypeRef Type, bool ByValue, bool IsOut);

    private static FrameArg?[] FrameArguments(LoweringContext context, CallExpr callExpression)
    {
        var result = new FrameArg?[callExpression.Args.Count];
        int methodIndex;
        GenericMethodInfo? generic = null;
        switch (callExpression.Target)
        {
            case ManagedTarget managedTarget: methodIndex = managedTarget.MethodIndex; generic = managedTarget.GenericIndex >= 0 ? context.Env.GenericOf(managedTarget.GenericIndex) : null; break;
            case VirtualTarget virtualTarget: methodIndex = virtualTarget.MethodIndex; break;
            default: return result;
        }
        var signature = SigFor(context, methodIndex, generic, callExpression.Args.Count > 0 ? callExpression.Args[0] : null);
        int k = 0;
        if (!signature.IsStatic)
        {
            if (callExpression.Args.Count > 0 && context.P.Types[signature.DeclaringType].IsValueType) result[0] = new FrameArg(ThisType(context, signature, generic), false, signature.Name == ".ctor");
            k = 1;
        }
        for (int j = 0; j < signature.Params.Length && k + j < callExpression.Args.Count; j++)
        {
            var parameter = signature.Params[j];
            if (parameter.ByRef) result[k + j] = new FrameArg(Unref(parameter.Type), false, parameter.IsOut);
            else if (context.Model.Classify(parameter.Type, out _, out _) == Il2CppModel.PassKind.LargeStruct) result[k + j] = new FrameArg(parameter.Type, true, false);
        }
        return result;
    }

    private static CallExpr? CallOf(Stmt statement) => statement switch
    {
        ExprStmt { Value: CallExpr call } => call,
        Assign { Value: CallExpr assignedCall } => assignedCall,
        _ => null,
    };

    public static bool PromoteStackObjects(LoweringContext context)
    {
        foreach (var block in context.Fn.Blocks)
            foreach (var statement in block.Stmts)
            {
                if (CallOf(statement) is not { } callExpression) continue;
                var kinds = FrameArguments(context, callExpression);
                for (int k = 0; k < kinds.Length; k++)
                    if (kinds[k] is { } info && Simplify.Fold(callExpression.Args[k]) is StackAddr stackAddress) LocalFor(context, stackAddress.Offset, info.Type);
            }
        if (context.Locals.Count == 0) return false;

        bool changed = false;

        foreach (var storeBlock in context.Fn.Blocks)
        {
            for (int i = 0; i < storeBlock.Stmts.Count; i++)
            {
                var currentStatement = storeBlock.Stmts[i];
                if (currentStatement is StoreStmt { IsLValue: false } store && Simplify.Fold(store.Address) is StackAddr storeAddress && LocalCovering(context, storeAddress.Offset, store.Bytes, out int relative) is { } local)
                {
                    store.MapExprs(e => e);
                    store.Value = ExprUtil.Map(store.Value, n => n is Load ? RewriteLoad(context, n, ref changed) : n);
                    if (relative == 0 && store.Bytes == local.Size && (store.IsFloat == local.IsFloat || local.IsStruct))
                    {
                        storeBlock.Stmts[i] = new Assign(local.Var, store.Value) { Addr = store.Addr, Block = storeBlock };
                        changed = true;
                    }
                    else if (relative == 0 && store.Bytes == local.Size && !local.IsStruct && ReinterpretConstant(store.Value, store.Bytes, local.IsFloat, false) is { } converted)
                    {
                        storeBlock.Stmts[i] = new Assign(local.Var, converted) { Addr = store.Addr, Block = storeBlock };
                        changed = true;
                    }
                    else if (local.IsStruct)
                    {
                        var terms = new AddressTerms { Constant = relative };
                        terms.Terms.Add((new VarRef(local.Var), 1));
                        var lvalue = LowerAccess(context, terms, store.Bytes, store.IsFloat, false, isStore: true);
                        if (lvalue is not null) { store.Address = lvalue; store.IsLValue = true; changed = true; }
                        else if (SplitConstantIntoLocal(context, storeBlock, i, store, local, relative)) { i--; changed = true; }
                        else if (SplitValueIntoLocal(context, storeBlock, i, store, local, relative)) { i--; changed = true; }
                        else if (Simplify.Fold(store.Value) is Const { Value: 0 } or FConst { Value: 0 } or Undef)
                        {
                            storeBlock.Stmts.RemoveAt(i--);
                            changed = true;
                        }
                    }
                    continue;
                }
                bool rewritten = false;
                currentStatement.MapExprs(e => ExprUtil.Map(e, n => n is Load ? RewriteLoad(context, n, ref rewritten) : n));
                changed |= rewritten;
            }
        }

        foreach (var argumentBlock in context.Fn.Blocks)
            foreach (var argumentStatement in argumentBlock.Stmts)
            {
                bool argumentsRewritten = false;
                argumentStatement.MapExprs(e => ExprUtil.Map(e, n => n is CallExpr argumentCall ? RewriteFrameArguments(context, argumentCall, ref argumentsRewritten) : n));
                changed |= argumentsRewritten;
            }

        foreach (var addressBlock in context.Fn.Blocks)
            foreach (var addressStatement in addressBlock.Stmts)
            {
                bool addressesRewritten = false;
                addressStatement.MapExprs(e => ExprUtil.Map(e, n => n is CallExpr addressCall ? RewriteFieldAddresses(context, addressCall, ref addressesRewritten) : n));
                changed |= addressesRewritten;
            }

        foreach (var constructorBlock in context.Fn.Blocks)
        {
            for (int i = 0; i < constructorBlock.Stmts.Count; i++)
            {
                if (constructorBlock.Stmts[i] is not ExprStmt { Value: CallExpr { Target: ManagedTarget managedTarget, Args: [AddrOf { Inner: VarRef { Var: var variable } }, ..] } constructorCall }) continue;
                var local = context.Locals.FirstOrDefault(l => l.Var == variable);
                if (local is null || !local.IsStruct || context.P.Methods[managedTarget.MethodIndex].Name != ".ctor") continue;
                constructorBlock.Stmts[i] = new Assign(variable, new NewValue(local.Cs, managedTarget.MethodIndex, managedTarget.GenericIndex, constructorCall.Args.Skip(1).ToList())) { Addr = constructorBlock.Stmts[i].Addr, Block = constructorBlock };
                changed = true;
            }
        }
        return changed;
    }

    private static Expr RewriteLoad(LoweringContext context, Expr expression, ref bool changed)
    {
        if (expression is not Load load || Simplify.Fold(load.Addr) is not StackAddr stackAddress || LocalCovering(context, stackAddress.Offset, load.Bytes, out int relative) is not { } local) return expression;
        if (relative == 0 && load.Bytes == local.Size && (load.IsFloat == local.IsFloat || local.IsStruct))
        {
            changed = true;
            Expr reference = new VarRef(local.Var);
            return !load.IsFloat && load.Bytes < 8 && load.Signed ? new Ext(true, load.Bytes * 8, reference) : reference;
        }
        if (!local.IsStruct) return expression;
        var terms = new AddressTerms { Constant = relative };
        terms.Terms.Add((new VarRef(local.Var), 1));
        var lowered = LowerAccess(context, terms, load.Bytes, load.IsFloat, load.Signed, isStore: false);
        if (lowered is null) return expression;
        changed = true;
        return lowered;
    }

    private static Expr RewriteFieldAddresses(LoweringContext context, CallExpr callExpression, ref bool changed)
    {
        var kinds = FrameArguments(context, callExpression);
        List<Expr>? arguments = null;
        for (int k = 0; k < kinds.Length; k++)
        {
            if (kinds[k] is not { ByValue: false } info || callExpression.Args[k] is AddrOf or StackAddr or Const) continue;
            var terms = Decompose(callExpression.Args[k]);
            if (terms.Terms.Count != 1 || terms.Terms[0].Coeff != 1 || terms.Constant <= 0 || !IsObjectLike(TypeOf(context, terms.Terms[0].Expr))) continue;
            var receiverType = TypeOf(context, terms.Terms[0].Expr).Ref;
            if (receiverType is null || receiverType.TypeDef < 0 || receiverType.Code is not (Et.Class or Et.ValueType or Et.GenericInst)) continue;
            int size = context.Model.SizeOf(Unref(info.Type), out _, out _);
            if (size <= 0) continue;
            var lowered = LowerAccess(context, terms, size, false, false, isStore: false, allowPack: false);
            if (lowered is not FieldAccess fieldAccess || !SameStorage(TypeOf(context, fieldAccess), StorageOf(context, Unref(info.Type)))) continue;
            arguments ??= callExpression.Args.ToList();
            arguments[k] = new AddrOf(fieldAccess);
        }
        if (arguments is null) return callExpression;
        changed = true;
        return callExpression with { Args = arguments };
    }

    private static Expr RewriteFrameArguments(LoweringContext context, CallExpr callExpression, ref bool changed)
    {
        var kinds = FrameArguments(context, callExpression);
        List<Expr>? arguments = null;
        for (int k = 0; k < kinds.Length; k++)
        {
            if (kinds[k] is not { } info || Simplify.Fold(callExpression.Args[k]) is not StackAddr stackAddress) continue;
            var local = context.Locals.FirstOrDefault(l => l.Offset == stackAddress.Offset);
            if (local is null || local.Size != context.Model.SizeOf(Unref(info.Type), out _, out _)) continue;
            arguments ??= callExpression.Args.ToList();
            arguments[k] = info.ByValue ? new VarRef(local.Var) : new AddrOf(new VarRef(local.Var));
        }
        if (arguments is null) return callExpression;
        changed = true;
        return callExpression with { Args = arguments };
    }

    private static bool SplitConstantIntoLocal(LoweringContext context, Block block, int index, StoreStmt store, StackLocal local, int relative)
    {
        ulong bits;
        switch (Simplify.Fold(store.Value))
        {
            case Const constant: bits = (ulong)constant.Value; break;
            case FConst floatConstant when store.IsFloat: bits = floatConstant.IsDouble ? (ulong)BitConverter.DoubleToInt64Bits(floatConstant.Value) : (uint)BitConverter.SingleToInt32Bits((float)floatConstant.Value); break;
            default: return false;
        }
        if (store.Bytes is < 2 or > 8) return false;
        var layout = context.Model.Layout(local.Type);
        var stores = SplitConstant(store, bits, LeafLayout(layout, context.Model.Layout), relative, f => new StackAddr(local.Offset + f.Offset), block);
        if (stores is null) return false;
        block.Stmts.RemoveAt(index);
        block.Stmts.InsertRange(index, stores);
        return true;
    }

    private static bool SplitValueIntoLocal(LoweringContext context, Block block, int index, StoreStmt store, StackLocal local, int relative)
    {
        if (SplitValue(store, LeafLayout(context.Model.Layout(local.Type), context.Model.Layout), relative, local.Offset, block) is not { } stores) return false;
        block.Stmts.RemoveAt(index);
        block.Stmts.InsertRange(index, stores);
        return true;
    }

    internal static List<Stmt>? SplitValue(StoreStmt store, TypeLayout layout, int relative, long localOffset, Block block)
    {
        if (store.IsFloat || store.Bytes is < 2 or > 8) return null;
        var value = Simplify.Fold(store.Value);
        bool fromStruct = value is StructPart;
        if (!fromStruct && !(value is VarRef { Var: { Class: RegClass.Int } variable } && variable.Bits >= store.Bytes * 8)) return null;
        int end = relative + store.Bytes;
        var parts = layout.Instance.Where(f => f.Offset < end && relative < f.Offset + f.Size).ToList();
        if (parts.Count == 0 || parts.Any(f => f.Offset < relative || f.Offset + f.Size > end || f.IsFloat || !f.Type.IsPrimitive || f.Size is not (1 or 2 or 4 or 8) || f.Size >= store.Bytes || !fromStruct && f.Type.Code is Et.Boolean or Et.Char)) return null;
        if (parts.Any(f => f.Offset != relative) && value is StructPart or VarRef { Var.Def: Assign { Value: Load or FieldAccess } }) return null;
        var stores = new List<Stmt>();
        foreach (var field in parts)
        {
            int shift = (field.Offset - relative) * 8;
            Expr shifted = shift == 0 ? value : new Bin(BinOp.LShr, value, new Const(shift), 64);
            stores.Add(new StoreStmt(new StackAddr(localOffset + field.Offset), new Trunc(shifted, field.Size * 8), field.Size) { Addr = store.Addr, Block = block });
        }
        return stores;
    }

    private static VarRef? RootVar(Expr expression)
    {
        while (expression is FieldAccess fieldAccess) expression = fieldAccess.Object;
        return expression as VarRef;
    }

    public static void RemoveDeadLocalStores(LoweringContext context)
    {
        if (context.Locals.Count == 0) return;
        var function = context.Fn;
        foreach (var local in context.Locals)
        {
            var variable = local.Var;

            if (function.Entry.Stmts.Count > 0)
            {
                var entry = function.Entry;
                for (int ei = 0; ei < entry.Stmts.Count; ei++)
                {
                    var entryStatement = entry.Stmts[ei];
                    if (entryStatement is StoreStmt { IsLValue: true } clearStore && RootVar(clearStore.Address)?.Var == variable && Simplify.Fold(clearStore.Value) is Const { Value: 0 } or FConst { Value: 0 } or Undef)
                    {
                        entry.Stmts.RemoveAt(ei--);
                        continue;
                    }
                    bool mentions = false;
                    foreach (var operand in entryStatement.Operands()) ExprUtil.Visit(operand, node => { if (node is VarRef reference && reference.Var == variable) mentions = true; });
                    if (mentions || entryStatement is Terminator) break;
                }
            }
            bool Mentions(Expr expression) { bool found = false; ExprUtil.Visit(expression, visitedNode => { if (visitedNode is VarRef visitedReference && visitedReference.Var == variable) found = true; }); return found; }

            (bool Uses, bool Kills, bool Partial) Effect(Stmt statement)
            {
                switch (statement)
                {
                    case Assign assign when assign.Dst == variable: return (Mentions(assign.Value), true, false);
                    case StoreStmt { IsLValue: true, Address: VarRef addressVariable } variableStore when addressVariable.Var == variable: return (Mentions(variableStore.Value), true, false);
                    case StoreStmt { IsLValue: true } fieldStore when RootVar(fieldStore.Address)?.Var == variable:
                        return (Mentions(fieldStore.Value) || (fieldStore.Address is FieldAccess fieldAccess && fieldAccess.Object is not VarRef && Mentions(fieldAccess.Object)), false, true);
                }
                if (CallOf(statement) is { } callExpression)
                {
                    var kinds = FrameArguments(context, callExpression);
                    bool kills = false, uses = false;
                    for (int k = 0; k < callExpression.Args.Count; k++)
                    {
                        if (callExpression.Args[k] is AddrOf { Inner: VarRef argumentReference } && argumentReference.Var == variable && kinds[k] is { IsOut: true }) kills = true;
                        else if (Mentions(callExpression.Args[k])) uses = true;
                    }
                    if (callExpression.Target is IndirectTarget indirectTarget && Mentions(indirectTarget.Address)) uses = true;
                    return (uses, kills, false);
                }
                foreach (var effectOperand in statement.Operands()) if (Mentions(effectOperand)) return (true, false, false);
                return (false, false, false);
            }

            bool Step(Stmt stepStatement, bool liveAfter)
            {
                var (uses, kills, partial) = Effect(stepStatement);
                if (partial) return liveAfter || uses;
                return uses || (liveAfter && !kills);
            }

            var liveOut = function.Blocks.ToDictionary(b => b, _ => false);
            bool changed = true;
            for (int guard = 0; changed && guard < 50; guard++)
            {
                changed = false;
                foreach (var reverseBlock in function.Blocks.AsEnumerable().Reverse())
                {
                    bool live = Cfg.SuccessorsOf(reverseBlock).Any(sc => LiveIn(sc));
                    if (live != liveOut[reverseBlock]) { liveOut[reverseBlock] = live; changed = true; }
                }
            }

            bool LiveIn(Block block)
            {
                bool live = liveOut[block];
                for (int i = block.Stmts.Count - 1; i >= 0; i--) live = Step(block.Stmts[i], live);
                foreach (var phi in block.Phis) foreach (var input in phi.Inputs.Values) if (Mentions(input)) live = true;
                return live;
            }

            foreach (var storeBlock in function.Blocks)
            {
                bool live = liveOut[storeBlock];
                for (int i = storeBlock.Stmts.Count - 1; i >= 0; i--)
                {
                    var blockStatement = storeBlock.Stmts[i];
                    var (_, _, partial) = Effect(blockStatement);
                    bool deadStore = !live && (partial || blockStatement is Assign { Value: not CallExpr } valueAssign && valueAssign.Dst == variable || blockStatement is StoreStmt { IsLValue: true, Address: VarRef writtenVariable } && writtenVariable.Var == variable);
                    if (deadStore && !(blockStatement is StoreStmt storeStatement && ExprUtil.HasCall(storeStatement.Value)) && !(blockStatement is Assign callAssign && ExprUtil.HasCall(callAssign.Value)))
                    {
                        storeBlock.Stmts.RemoveAt(i);
                        continue;
                    }
                    live = Step(blockStatement, live);
                }
            }
        }
    }

    private const int SlotEscapeExtent = 128;

    private static void NarrowFrameConstants(IrFunction function)
    {
        var narrow = new HashSet<long>();
        foreach (var block in function.Blocks)
        {
            foreach (var statement in block.Stmts)
            {
                void Scan(Expr expression)
                {
                    if (expression is Load { Bytes: 4 or 2 or 1 } load && Simplify.Fold(load.Addr) is StackAddr stackAddress) narrow.Add(stackAddress.Offset & ~7L);
                    else foreach (var child in ExprUtil.Children(expression)) Scan(child);
                }
                if (statement is StoreStmt { IsLValue: false, Bytes: 4 or 2 or 1 } narrowStore && Simplify.Fold(narrowStore.Address) is StackAddr narrowAddress) narrow.Add(narrowAddress.Offset & ~7L);
                foreach (var operand in statement.Operands()) Scan(operand);
            }
        }
        if (narrow.Count == 0) return;
        foreach (var storeBlock in function.Blocks)
        {
            for (int i = 0; i < storeBlock.Stmts.Count; i++)
            {
                if (storeBlock.Stmts[i] is not StoreStmt { IsLValue: false, Bytes: 8 } store || Simplify.Fold(store.Address) is not StackAddr storeAddress || !narrow.Contains(storeAddress.Offset & ~7L)) continue;
                var value = Simplify.Fold(store.Value);
                Expr low, high;
                switch (value)
                {
                    case Const { Value: 0 }: low = high = new Const(0, 32); break;
                    case Undef: low = high = new Undef(); break;
                    case FConst { Value: 0 }: low = high = new FConst(0, false); break;
                    case Const constant: low = new Const((int)constant.Value, 32); high = new Const((int)(constant.Value >> 32), 32); break;
                    default: continue;
                }
                bool isFloat = store.IsFloat || value is FConst;
                var lowStore = new StoreStmt(new StackAddr(storeAddress.Offset), low, 4, isFloat) { Addr = store.Addr, Block = storeBlock };
                var highStore = new StoreStmt(new StackAddr(storeAddress.Offset + 4), high, 4, isFloat) { Addr = store.Addr, Block = storeBlock };
                storeBlock.Stmts.RemoveAt(i);
                storeBlock.Stmts.InsertRange(i, new Stmt[] { lowStore, highStore });
                i++;
            }
        }
    }

    internal static void NarrowVectorSpills(IrFunction function)
    {
        var accesses = new List<(long Off, int Bytes, bool IsFloat, bool IsLoad)>();
        var escapes = new List<long>();
        void Scan(Expr expression)
        {
            if (expression is Load load && Simplify.Fold(load.Addr) is StackAddr loadAddress) { accesses.Add((loadAddress.Offset, load.Bytes, load.IsFloat, true)); return; }
            if (expression is StackAddr escaped) { escapes.Add(escaped.Offset); return; }
            foreach (var child in ExprUtil.Children(expression)) Scan(child);
        }
        foreach (var block in function.Blocks)
        {
            DecompileBudget.Check();
            foreach (var statement in block.Stmts)
            {
                if (statement is StoreStmt { IsLValue: false } store && Simplify.Fold(store.Address) is StackAddr storeAddress)
                {
                    accesses.Add((storeAddress.Offset, store.Bytes, store.IsFloat, false));
                    Scan(store.Value);
                    continue;
                }
                foreach (var operand in statement.Operands()) Scan(operand);
            }
            foreach (var phi in block.Phis) foreach (var input in phi.Inputs.Values) Scan(input);
        }
        var narrowed = new Dictionary<long, int>();
        foreach (long offset in accesses.Where(a => a is { Bytes: 16, IsFloat: true, IsLoad: false }).Select(a => a.Off).Distinct())
        {
            var overlapping = accesses.Where(a => a.Off < offset + 16 && offset < a.Off + a.Bytes).ToList();
            var loads = overlapping.Where(a => a.IsLoad).ToList();
            if (loads.Count == 0 || loads.Any(a => a.Off != offset || !a.IsFloat || a.Bytes != loads[0].Bytes || a.Bytes is not (4 or 8))) continue;
            if (overlapping.Any(a => !a.IsLoad && (a.Off != offset || !a.IsFloat || a.Bytes != 16 && a.Bytes != loads[0].Bytes))) continue;
            if (escapes.Any(e => offset + 16 > e && offset < e + SlotEscapeExtent)) continue;
            narrowed[offset] = loads[0].Bytes;
        }
        if (narrowed.Count == 0) return;
        var wide = function.Blocks.SelectMany(b => b.Stmts).OfType<StoreStmt>().Where(s => !s.IsLValue && s.Bytes == 16 && Simplify.Fold(s.Address) is StackAddr).ToList();
        foreach (var store in wide)
            if (Simplify.Fold(store.Address) is StackAddr address && narrowed.TryGetValue(address.Offset, out int bytes) && LowLane(store.Value, bytes) is null) narrowed.Remove(address.Offset);
        foreach (var block in function.Blocks)
            for (int i = 0; i < block.Stmts.Count; i++)
            {
                if (block.Stmts[i] is not StoreStmt { IsLValue: false, Bytes: 16 } store || Simplify.Fold(store.Address) is not StackAddr address || !narrowed.TryGetValue(address.Offset, out int bytes)) continue;
                block.Stmts[i] = new StoreStmt(address, LowLane(store.Value, bytes)!, bytes, true) { Addr = store.Addr, Block = block };
            }
    }

    private static Expr? LowLane(Expr value, int bytes) => (value, bytes) switch
    {
        (FConst { IsDouble: false } single, 4) => single,
        (FConst { IsDouble: true } wide, 8) => wide,
        (Pack { Lanes: [var first, ..] }, 4) when first.Bits == 32 => first,
        (VarRef { Var: { Class: RegClass.Float } variable } reference, _) when variable.Bits == bytes * 8 => reference,
        _ => null,
    };

    private sealed class FrameSlot
    {
        public long Offset;
        public int Bytes;
        public bool IsFloat;
        public bool Conflict;
        public int Reads;
        public Var? Var;
        public List<(Block B, int Index, StoreStmt S)> Stores = new();
        public List<(Block B, int Index)> Loads = new();
        public Expr? Subst;
    }

    public static bool DemoteStackSlots(LoweringContext context, bool substituteOnly = false)
    {
        var function = context.Fn;
        bool anySubst = false;
        if (!substituteOnly) NarrowFrameConstants(function);
        if (!substituteOnly) NarrowVectorSpills(function);
        var slots = new Dictionary<long, FrameSlot>();
        var escapes = new List<long>();
        var zeroStores = new List<(long Off, StoreStmt S, Block B, int Index)>();
        var ranges = new HashSet<(long Off, int Bytes)>();
        Block? currentBlock = null;
        int currentIndex = 0;

        FrameSlot Access(long offset, int bytes, bool isFloat, bool isRead)
        {
            ranges.Add((offset, bytes));
            if (!slots.TryGetValue(offset, out var accessSlot)) slots[offset] = accessSlot = new FrameSlot { Offset = offset, Bytes = bytes, IsFloat = isFloat };
            else if (accessSlot.Bytes != bytes || accessSlot.IsFloat != isFloat) accessSlot.Conflict = true;
            if (isRead) { accessSlot.Reads++; accessSlot.Loads.Add((currentBlock!, currentIndex)); }
            return accessSlot;
        }

        void Walk(Expr expression)
        {
            if (expression is Load load && Simplify.Fold(load.Addr) is StackAddr loadAddress) { Access(loadAddress.Offset, load.Bytes, load.IsFloat, true); return; }
            if (expression is StackAddr escapedAddress) { escapes.Add(escapedAddress.Offset); return; }
            foreach (var child in ExprUtil.Children(expression)) Walk(child);
        }

        foreach (var block in function.Blocks)
            for (int statementIndex = 0; statementIndex < block.Stmts.Count; statementIndex++)
            {
                var statement = block.Stmts[statementIndex];
                currentBlock = block;
                currentIndex = statementIndex;
                if (statement is StoreStmt { IsLValue: false } store && Simplify.Fold(store.Address) is StackAddr stackAddress)
                {
                    if (Simplify.Fold(store.Value) is Const { Value: 0 } or FConst { Value: 0 } or Undef) zeroStores.Add((stackAddress.Offset, store, block, statementIndex));
                    else Access(stackAddress.Offset, store.Bytes, store.IsFloat, false).Stores.Add((block, statementIndex, store));
                    Walk(store.Value);
                    continue;
                }
                foreach (var operand in statement.Operands()) Walk(operand);
            }
        foreach (var phiBlock in function.Blocks)
            foreach (var phi in phiBlock.Phis)
                foreach (var (predecessor, input) in phi.Inputs)
                {
                    currentBlock = predecessor;
                    currentIndex = int.MaxValue;
                    Walk(input);
                }
        foreach (var (zeroOffset, zeroStore, zeroBlock, zeroIndex) in zeroStores)
        {
            ranges.Add((zeroOffset, zeroStore.Bytes));
            if (!slots.TryGetValue(zeroOffset, out var zeroSlot)) slots[zeroOffset] = zeroSlot = new FrameSlot { Offset = zeroOffset, Bytes = zeroStore.Bytes, IsFloat = zeroStore.IsFloat };
            else if (zeroSlot.Bytes != zeroStore.Bytes) zeroSlot.Conflict = true;
            zeroSlot.Stores.Add((zeroBlock, zeroIndex, zeroStore));
        }
        if (slots.Count == 0) return false;

        var ordered = slots.Values.OrderBy(x => x.Offset).ToList();
        for (int i = 0; i < ordered.Count; i++)
            for (int j = i + 1; j < ordered.Count && ordered[j].Offset < ordered[i].Offset + ordered[i].Bytes; j++)
                ordered[i].Conflict = ordered[j].Conflict = true;
        foreach (var conflictSlot in ordered)
        {
            foreach (var (rangeOffset, rangeBytes) in ranges)
                if (rangeOffset < conflictSlot.Offset + conflictSlot.Bytes && conflictSlot.Offset < rangeOffset + rangeBytes && !(rangeOffset == conflictSlot.Offset && rangeBytes == conflictSlot.Bytes)) conflictSlot.Conflict = true;
            foreach (long escape in escapes)
                if (conflictSlot.Offset + conflictSlot.Bytes > escape && conflictSlot.Offset < escape + SlotEscapeExtent) conflictSlot.Conflict = true;
            foreach (var local in context.Locals)
                if (conflictSlot.Offset < local.Offset + local.Size && local.Offset < conflictSlot.Offset + conflictSlot.Bytes) conflictSlot.Conflict = true;
            if (conflictSlot.Bytes is not (1 or 2 or 4 or 8)) conflictSlot.Conflict = true;
        }

        var controlFlowGraph = new Cfg(function);
        foreach (var candidateSlot in ordered)
        {
            if (candidateSlot.Conflict || candidateSlot.Stores.Count != 1 || candidateSlot.Reads == 0) continue;
            var (storeBlock, storeIndex, storeStatement) = candidateSlot.Stores[0];
            if (!Optimizer.IsTrivial(storeStatement.Value) || storeStatement.Value is Undef) continue;
            bool mutableRef = false;
            ExprUtil.Visit(storeStatement.Value, node => { if (node is VarRef reference && reference.Var.IsMutable) mutableRef = true; });
            if (mutableRef || candidateSlot.Loads.Any(l => !(l.B == storeBlock ? l.Index > storeIndex : controlFlowGraph.Dominates(storeBlock, l.B)))) continue;
            Expr value = storeStatement.Value;
            if (!candidateSlot.IsFloat && candidateSlot.Bytes < 8) value = new Trunc(value, candidateSlot.Bytes * 8);
            candidateSlot.Subst = value;
            anySubst = true;
        }
        if (substituteOnly && !anySubst) return false;

        foreach (var variableSlot in ordered)
        {
            if (substituteOnly || variableSlot.Conflict || variableSlot.Reads == 0 || variableSlot.Subst is not null) continue;
            int id = Interlocked.Increment(ref _tempId);
            variableSlot.Var = variableSlot.IsFloat
                ? new Var(RegClass.Float, -7000 - id, 1) { Bits = variableSlot.Bytes * 8 }
                : new Var(RegClass.Int, -7000 - id, 1) { Bits = Math.Min(variableSlot.Bytes * 8, 64) };
            if (variableSlot.IsFloat) variableSlot.Var.Type = variableSlot.Bytes == 8 ? CsType.Double : CsType.Single;
            variableSlot.Var.IsMutable = true;
        }

        Expr Rewrite(Expr original) => ExprUtil.Map(original, rewriteNode =>
        {
            if (rewriteNode is Load slotLoad && Simplify.Fold(slotLoad.Addr) is StackAddr substituteAddress && slots.TryGetValue(substituteAddress.Offset, out var slotInfo) && slotInfo.Subst is { } substitute && slotInfo.Bytes == slotLoad.Bytes && slotInfo.IsFloat == slotLoad.IsFloat)
                return slotLoad.IsFloat || slotLoad.Bytes == 8 ? substitute : new Ext(slotLoad.Signed, slotLoad.Bytes * 8, substitute);
            if (rewriteNode is Load stackLoad && Simplify.Fold(stackLoad.Addr) is StackAddr variableAddress && slots.TryGetValue(variableAddress.Offset, out var loadSlot) && loadSlot.Var is not null && loadSlot.Bytes == stackLoad.Bytes && loadSlot.IsFloat == stackLoad.IsFloat)
            {
                Expr variableReference = new VarRef(loadSlot.Var);
                return stackLoad.IsFloat || stackLoad.Bytes == 8 ? variableReference : new Ext(stackLoad.Signed, stackLoad.Bytes * 8, variableReference);
            }
            return rewriteNode;
        });

        foreach (var rewriteBlock in function.Blocks)
        {
            for (int i = 0; i < rewriteBlock.Stmts.Count; i++)
            {
                var rewriteStatement = rewriteBlock.Stmts[i];
                if (rewriteStatement is StoreStmt { IsLValue: false } slotStore && Simplify.Fold(slotStore.Address) is StackAddr storeAddress && slots.TryGetValue(storeAddress.Offset, out var storeSlot) && !storeSlot.Conflict && storeSlot.Bytes == slotStore.Bytes)
                {
                    if (storeSlot.Subst is not null) { rewriteBlock.Stmts.RemoveAt(i--); continue; }
                    if (storeSlot.Var is null && substituteOnly) continue;
                    if (storeSlot.Var is null)
                    {
                        if (ExprUtil.HasCall(slotStore.Value)) continue;
                        rewriteBlock.Stmts.RemoveAt(i--);
                        continue;
                    }
                    Expr value = Rewrite(slotStore.Value);
                    if (!storeSlot.IsFloat && storeSlot.Bytes < 8) value = new Trunc(value, storeSlot.Bytes * 8);
                    rewriteBlock.Stmts[i] = new Assign(storeSlot.Var, value) { Addr = slotStore.Addr, Block = rewriteBlock };
                }
                else rewriteStatement.MapExprs(Rewrite);
            }
            foreach (var phi in rewriteBlock.Phis)
                foreach (var inputPredecessor in phi.Inputs.Keys.ToList()) phi.Inputs[inputPredecessor] = Rewrite(phi.Inputs[inputPredecessor]);
        }
        return anySubst;
    }
}
