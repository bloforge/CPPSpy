using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    private sealed class AddressTerms
    {
        public List<(Expr Expr, long Coeff)> Terms { get; } = new();
        public long Constant { get; set; }
    }

    private static Expr SeeAddress(Expr expression, int depth = 5)
    {
        if (depth <= 0) return expression;
        return ExprUtil.Map(expression, node =>
        {
            if (node is VarRef { Var.Def: Assign { Value: var valueExpression } } && IsAddressArithmetic(valueExpression)) return SeeAddress(valueExpression, depth - 1);
            if (node is VarRef { Var.PhiDef: { } phi } && SameAddressInputs(phi, depth - 1) is { } shared) return shared;
            return node;
        });
    }

    internal static Expr? SameAddressInputs(PhiNode phi, int depth)
    {
        if (depth <= 0 || phi.Inputs.Count == 0) return null;
        Expr? shared = null;
        foreach (var input in phi.Inputs.Values)
        {
            if (input is VarRef { Var: var self } && self == phi.Dst) return null;
            var seen = SeeAddress(input, depth);
            if (seen is VarRef || !IsAddressArithmetic(seen)) return null;
            if (shared is null) shared = seen;
            else if (!shared.Equals(seen)) return null;
        }
        return shared;
    }

    private static bool IsAddressArithmetic(Expr expression) => expression switch
    {
        Const or StackAddr or VarRef or ClassOf or StaticBase => true,
        Bin { Op: BinOp.Add or BinOp.Sub or BinOp.Shl or BinOp.Mul } binary => IsAddressArithmetic(binary.A) && IsAddressArithmetic(binary.B),
        Ext extension => IsAddressArithmetic(extension.A),
        Trunc truncate => IsAddressArithmetic(truncate.A),
        _ => false,
    };

    private static AddressTerms Decompose(Expr address)
    {
        address = SeeAddress(address);
        var terms = new AddressTerms();
        void Walk(Expr expression, long multiplier)
        {
            switch (expression)
            {
                case Const constant: terms.Constant += constant.Value * multiplier; return;
                case Bin { Op: BinOp.Add } addBinary when addBinary.Width == 64: Walk(addBinary.A, multiplier); Walk(addBinary.B, multiplier); return;
                case Bin { Op: BinOp.Sub } subtractBinary when subtractBinary.Width == 64: Walk(subtractBinary.A, multiplier); Walk(subtractBinary.B, -multiplier); return;
                case Bin { Op: BinOp.Shl, B: Const shiftAmount } shiftBinary when shiftBinary.Width == 64 && shiftAmount.Value is >= 0 and < 16: Walk(shiftBinary.A, multiplier << (int)shiftAmount.Value); return;
                case Bin { Op: BinOp.Mul, B: Const factor } multiplyBinary when multiplyBinary.Width == 64: Walk(multiplyBinary.A, multiplier * factor.Value); return;
                default: terms.Terms.Add((expression, multiplier)); return;
            }
        }
        Walk(address, 1);
        return terms;
    }

    private static bool IsObjectLike(CsType type) => type.Kind is CsKind.Ref or CsKind.Struct or CsKind.Pointer && type.Ref is not null;

    public static bool LowerMemory(LoweringContext context)
    {
        bool changed = false;
        foreach (var block in context.Fn.Blocks)
        {
            foreach (var statement in block.Stmts)
            {
                if (statement is StoreStmt { IsLValue: false } store)
                {
                    store.MapExprs(e => e);
                    if (LowerStoreTarget(context, store)) changed = true;
                }
                statement.MapExprs(expression => ExprUtil.Map(expression, node =>
                {
                    if (node is Load load && LowerLoad(context, load) is { } lowered) { changed = true; return lowered; }
                    return node;
                }));
            }
        }
        return changed;
    }

    private static Expr? ArrayEmptyCall(LoweringContext context, Load load)
    {
        int depth = 0;
        Expr current = load;
        while (current is Load { Bytes: 8 } innerLoad)
        {
            current = innerLoad.Addr is Bin { Op: BinOp.Add, B: Const } addition ? addition.A : innerLoad.Addr;
            depth++;
        }
        if (depth != 4 || current is not MethodSpecOf methodSpec) return null;
        var generic = context.Env.GenericOf(methodSpec.SpecIndex);
        if (generic is null) return null;
        var method = context.P.Methods[generic.MethodDefIndex];
        if (method.Name != "Empty" || context.P.Types[method.TypeIndex].Name != "Array") return null;
        return new CallExpr(new ManagedTarget(generic.MethodDefIndex, methodSpec.SpecIndex), new List<Expr>(), 64);
    }

    private static Expr? LowerLoad(LoweringContext context, Load load)
    {
        if (ArrayEmptyCall(context, load) is { } empty) return empty;
        if (load.Addr is BoxedData boxedData) return new UnboxValue(boxedData.Obj, load.Bytes, load.Signed, load.IsFloat);
        if (load.Addr is Const address && ReadOnlyConstant(context.Env.Image, (ulong)address.Value, load) is { } folded) return folded;
        var terms = Decompose(load.Addr);
        return LowerAccess(context, terms, load.Bytes, load.IsFloat, load.Signed, isStore: false);
    }

    private static bool LowerStoreTarget(LoweringContext context, StoreStmt store)
    {
        var terms = Decompose(store.Address);
        var lvalue = LowerAccess(context, terms, store.Bytes, store.IsFloat, false, isStore: true);
        if (lvalue is null) return false;
        store.Address = lvalue;
        store.IsLValue = true;
        return true;
    }

    private static Expr? LowerAccess(LoweringContext context, AddressTerms terms, int bytes, bool isFloat, bool signed, bool isStore, bool allowPack = true)
    {
        var direct = LowerAccessCore(context, terms, bytes, isFloat, signed, isStore);
        if (!allowPack || isStore || bytes is not (8 or 16) || (!isFloat && bytes != 8)) return direct;

        if (direct is not null)
        {
            var directType = TypeOf(context, direct);
            if (isFloat ? (bytes == 8 && directType.Kind == CsKind.Double) : directType.Kind != CsKind.Struct) return direct;
        }
        var parts = new List<Expr>();
        for (int k = 0; k < bytes / 4; k++)
        {
            var offsetTerms = new AddressTerms { Constant = terms.Constant + 4 * k };
            offsetTerms.Terms.AddRange(terms.Terms);
            var part = LowerAccess(context, offsetTerms, 4, true, false, false, allowPack: false);
            if (part is null || TypeOf(context, part).Kind != CsKind.Float) return direct;
            parts.Add(part);
        }
        return new Pack(parts);
    }

    private static Expr? LowerAccessCore(LoweringContext context, AddressTerms terms, int bytes, bool isFloat, bool signed, bool isStore)
    {
        var env = context.Env;
        (Expr Expr, long Coeff)? receiver = null;
        foreach (var term in terms.Terms)
            if (term.Coeff == 1 && (IsObjectLike(TypeOf(context, term.Expr)) || term.Expr is ClassOf or StaticBase)) { receiver = term; break; }
        if (receiver is null) return null;
        var baseExpr = receiver.Value.Expr;
        var scaled = terms.Terms.Where(t => !ReferenceEquals(t.Expr, baseExpr)).ToList();

        if (baseExpr is ClassOf classReference)
        {
            if (!isStore && scaled.Count == 0 && terms.Constant == env.Class.StaticFields && bytes == 8) return new StaticBase(classReference.TypeIndex);
            return null;
        }
        if (baseExpr is StaticBase staticBaseReference)
        {
            if (scaled.Count != 0) return null;
            var staticsType = context.P.TypeTable.Get(staticBaseReference.TypeIndex);
            if (staticsType.TypeDef < 0) return null;
            var statics = context.Model.Layout(staticsType);
            var staticField = statics.StaticAt((int)terms.Constant);
            bool structField = staticField is not null && staticField.Type.IsValueType && !(staticField.Type.TypeDef >= 0 && context.P.Types[staticField.Type.TypeDef].IsEnum);
            if (staticField is not null && (bytes == staticField.Size || staticField.Size == 0 || (bytes < staticField.Size && !structField))) return new StaticFieldAccess(staticField.FieldIndex, bytes);
            var cover = statics.StaticCovering((int)terms.Constant);
            if (cover is null || cover.Type.TypeDef < 0 || !cover.Type.IsValueType) return null;
            var inner = FieldPath(context, context.Model.Layout(cover.Type), (int)terms.Constant - cover.Offset, bytes, new List<FieldSlot>());
            if (inner is null) return null;
            Expr acc = new StaticFieldAccess(cover.FieldIndex, cover.Size);
            for (int i = 0; i < inner.Count; i++) acc = new FieldAccess(acc, inner[i].FieldIndex, i == inner.Count - 1 ? bytes : inner[i].Size);
            return acc;
        }

        var receiverType = TypeOf(context, baseExpr);
        var typeReference = receiverType.Ref;
        if (typeReference is null) return null;

        if (typeReference.Code is Et.SzArray or Et.Array && typeReference.Element is { } elementType)
        {
            if (scaled.Count == 0 && terms.Constant == 0x18 && bytes is 4 or 8 && !isStore) return new ArrayLength(baseExpr);
            int elemSize = context.Model.SizeOf(elementType, out _, out bool known);
            if (!known || elemSize <= 0 || terms.Constant < 0x20) return null;
            long rest = terms.Constant - 0x20;
            if (scaled.Count > 1 || (scaled.Count == 1 && scaled[0].Coeff != elemSize)) return null;
            Expr elementIndex = scaled.Count == 0 ? new Const(rest / elemSize) : StripIndex(scaled[0].Expr);
            if (scaled.Count == 1 && rest >= elemSize) elementIndex = new Bin(BinOp.Add, elementIndex, new Const(rest / elemSize), 64);
            int within = (int)(rest % elemSize);
            if (!IsStructElement(context, elementType) || (within == 0 && bytes == elemSize))
                return within == 0 ? new ArrayElem(baseExpr, elementIndex, bytes, isFloat) : null;
            var elementPath = FieldPath(context, context.Model.Layout(elementType), within, bytes, new List<FieldSlot>());
            if (elementPath is null || (isStore && elementPath[^1].Size != bytes)) return null;
            return FieldChain(new ArrayElem(baseExpr, elementIndex, elemSize, false), elementPath, bytes);
        }

        if (typeReference.Code == Et.String)
        {
            if (scaled.Count == 0 && terms.Constant == 0x10 && bytes == 4 && !isStore) return new StringLength(baseExpr);
            if (bytes == 2 && !isStore && terms.Constant >= 0x14)
            {
                long rest = terms.Constant - 0x14;
                if (scaled.Count == 0 && rest % 2 == 0) return new StringChar(baseExpr, new Const(rest / 2));
                if (scaled.Count == 1 && scaled[0].Coeff == 2 && rest % 2 == 0)
                {
                    Expr index = StripIndex(scaled[0].Expr);
                    if (rest != 0) index = new Bin(BinOp.Add, index, new Const(rest / 2), 64);
                    return new StringChar(baseExpr, index);
                }
            }
            return null;
        }

        if (scaled.Count != 0 || typeReference.TypeDef < 0) return null;
        if (typeReference.Code is not (Et.Class or Et.ValueType or Et.GenericInst)) return null;
        var layout = context.Model.Layout(typeReference);
        var path = FieldPath(context, layout, (int)terms.Constant, bytes, new List<FieldSlot>());
        if (path is null) return null;
        Expr result = baseExpr;
        for (int i = 0; i < path.Count; i++)
            result = new FieldAccess(result, path[i].FieldIndex, i == path.Count - 1 ? bytes : path[i].Size);
        return result;
    }

    internal static Expr FieldChain(Expr root, List<FieldSlot> path, int bytes)
    {
        Expr result = root;
        for (int i = 0; i < path.Count; i++)
            result = new FieldAccess(result, path[i].FieldIndex, i == path.Count - 1 ? bytes : path[i].Size);
        return result;
    }

    private static bool IsStructElement(LoweringContext context, TypeRef elementType) =>
        elementType.Code is Et.ValueType or Et.GenericInst && elementType.IsValueType && elementType.TypeDef >= 0 && !context.P.Types[elementType.TypeDef].IsEnum;

    private static Expr StripIndex(Expr expression)
    {
        while (expression is Ext extension && extension.FromBits == 32) expression = extension.A is Trunc truncate ? truncate.A : extension.A;
        return expression;
    }

    private static List<FieldSlot>? FieldPath(LoweringContext context, TypeLayout layout, int offset, int bytes, List<FieldSlot> prefix, int depth = 0)
    {
        if (depth > 4) return null;
        var exact = layout.InstanceAt(offset);
        if (exact is not null && (bytes <= exact.Size || exact.Size == 0))
        {
            var fieldType = exact.Type;
            if (bytes < exact.Size && (fieldType.Code == Et.ValueType || fieldType.Code == Et.GenericInst) && fieldType.IsValueType && fieldType.TypeDef >= 0 && !context.P.Types[fieldType.TypeDef].IsEnum)
            {
                var inner = FieldPath(context, context.Model.Layout(fieldType), 0, bytes, new List<FieldSlot>(prefix) { exact }, depth + 1);
                return inner;
            }
            return new List<FieldSlot>(prefix) { exact };
        }
        var cover = layout.InstanceCovering(offset);
        if (cover is not null && (cover.Type.Code == Et.ValueType || cover.Type.Code == Et.GenericInst) && cover.Type.IsValueType && cover.Type.TypeDef >= 0)
            return FieldPath(context, context.Model.Layout(cover.Type), offset - cover.Offset, bytes, new List<FieldSlot>(prefix) { cover }, depth + 1);
        return null;
    }

    public static bool SplitWideConstantStores(LoweringContext context)
    {
        bool changed = false;
        foreach (var block in context.Fn.Blocks)
        {
            for (int i = 0; i < block.Stmts.Count; i++)
            {
                if (block.Stmts[i] is not StoreStmt { IsLValue: false, Bytes: >= 2 and <= 8 } store) continue;
                ulong bits;
                switch (Simplify.Fold(store.Value))
                {
                    case Const constant: bits = (ulong)constant.Value; break;
                    case FConst floatConstant when store.IsFloat: bits = floatConstant.IsDouble ? (ulong)BitConverter.DoubleToInt64Bits(floatConstant.Value) : (uint)BitConverter.SingleToInt32Bits((float)floatConstant.Value); break;
                    default: continue;
                }
                var terms = Decompose(store.Address);
                (Expr Expr, long Coeff)? receiver = null;
                foreach (var term in terms.Terms)
                    if (term.Coeff == 1 && IsObjectLike(TypeOf(context, term.Expr))) { receiver = term; break; }
                if (receiver is null || terms.Terms.Count != 1) continue;
                var typeReference = TypeOf(context, receiver.Value.Expr).Ref;
                if (typeReference is null || typeReference.TypeDef < 0 || typeReference.Code is not (Et.Class or Et.ValueType or Et.GenericInst)) continue;
                var layout = context.Model.Layout(typeReference);
                int start = (int)terms.Constant;
                if (FieldPath(context, layout, start, store.Bytes, new List<FieldSlot>()) is not null) continue;
                var stores = SplitConstant(store, bits, LeafLayout(layout, context.Model.Layout), start, f => f.Offset == start ? store.Address : new Bin(BinOp.Add, store.Address, new Const(f.Offset - start), 64), block);
                if (stores is null) continue;
                block.Stmts.RemoveAt(i);
                block.Stmts.InsertRange(i, stores);
                i += stores.Count - 1;
                changed = true;
            }
        }
        return changed;
    }

    internal static TypeLayout LeafLayout(TypeLayout layout, Func<TypeRef, TypeLayout> layoutOf, int depth = 0)
    {
        var flat = new TypeLayout { TypeDef = layout.TypeDef, IsValueType = layout.IsValueType, IsEnum = layout.IsEnum, Size = layout.Size };
        foreach (var field in layout.Instance)
        {
            if (depth < 4 && field.Type is { IsValueType: true, TypeDef: >= 0 } && !field.Type.IsPrimitive && layoutOf(field.Type) is { IsEnum: false } inner && inner.Instance.Count > 0)
            {
                foreach (var leaf in LeafLayout(inner, layoutOf, depth + 1).Instance)
                    flat.Instance.Add(new FieldSlot { FieldIndex = leaf.FieldIndex, Owner = leaf.Owner, Name = leaf.Name, Type = leaf.Type, Offset = field.Offset + leaf.Offset, Size = leaf.Size, IsFloat = leaf.IsFloat });
                continue;
            }
            flat.Instance.Add(field);
        }
        return flat;
    }

    internal static List<Stmt>? SplitConstant(StoreStmt store, ulong bits, TypeLayout layout, int start, Func<FieldSlot, Expr> addressOf, Block block)
    {
        int end = start + store.Bytes;
        var parts = new List<FieldSlot>();
        bool ok = true;
        for (int pos = start; pos < end && ok;)
        {
            var field = layout.InstanceAt(pos);
            if (field is null)
            {
                int next = layout.Instance.Where(x => x.Offset > pos && x.Offset < end).Select(x => x.Offset).DefaultIfEmpty(end).Min();
                ulong gap = (bits >> ((pos - start) * 8)) & (next - pos >= 8 ? ulong.MaxValue : (1UL << ((next - pos) * 8)) - 1);
                ok = gap == 0;
                pos = next;
                continue;
            }
            ok = field.Size is 1 or 2 or 4 or 8 && field.Type.IsPrimitive && pos + field.Size <= end;
            if (ok) { parts.Add(field); pos += field.Size; }
        }
        if (!ok || parts.Count < (bits == 0 ? 1 : 2)) return null;

        var stores = new List<Stmt>();
        foreach (var storedField in parts)
        {
            int shift = (storedField.Offset - start) * 8;
            ulong raw = (bits >> shift) & (storedField.Size == 8 ? ulong.MaxValue : (1UL << (storedField.Size * 8)) - 1);
            Expr value;
            bool isFloat = storedField.Type.Code is Et.R4 or Et.R8;
            if (storedField.Type.Code == Et.R4) value = new FConst(BitConverter.Int32BitsToSingle((int)raw), false);
            else if (storedField.Type.Code == Et.R8) value = new FConst(BitConverter.Int64BitsToDouble((long)raw), true);
            else
            {
                long constantValue = storedField.Type.Code switch { Et.I1 => (sbyte)raw, Et.I2 => (short)raw, Et.I4 => (int)raw, _ => (long)raw };
                value = new Const(constantValue, storedField.Size == 8 ? 64 : 32);
            }
            stores.Add(new StoreStmt(addressOf(storedField), value, storedField.Size, isFloat) { Addr = store.Addr, Block = block });
        }
        return stores;
    }

    private static bool IsSingleFloat(Expr e) => e switch
    {
        FConst { IsDouble: false } => true,
        StructPart { IsDouble: false } => true,
        FBin { IsDouble: false } or FUn { IsDouble: false } => true,
        Trunc { Width: 32 } => true,
        Load { IsFloat: true, Bytes: 4 } => true,
        VarRef { Var.Class: RegClass.Float } floatReference => floatReference.Var.Bits == 32,
        VarRef variableReference => variableReference.Var.Type.Kind == CsKind.Float,
        FieldAccess { Bytes: 4 } => true,
        _ => false,
    };

    public static bool ExpandPackedStores(LoweringContext context)
    {
        bool changed = false;
        foreach (var block in context.Fn.Blocks)
        {
            for (int i = 0; i < block.Stmts.Count; i++)
            {
                if (block.Stmts[i] is not StoreStmt { IsLValue: false } store) continue;
                var value = Simplify.Fold(store.Value);

                if (store.IsFloat && store.Bytes == 8 && IsSingleFloat(value))
                {
                    block.Stmts[i] = new StoreStmt(store.Address, value, 4, true) { Addr = store.Addr, Block = block, IsLValue = false };
                    changed = true;
                    continue;
                }
                if (value is not Pack pack) continue;
                int lanes = Math.Min(pack.Lanes.Count, store.Bytes / 4);
                var stores = new List<Stmt>();
                for (int k = 0; k < lanes; k++)
                    stores.Add(new StoreStmt(k == 0 ? store.Address : new Bin(BinOp.Add, store.Address, new Const(4 * k), 64), pack.Lanes[k], 4, true) { Addr = store.Addr, Block = block });
                block.Stmts.RemoveAt(i);
                block.Stmts.InsertRange(i, stores);
                i += stores.Count - 1;
                changed = true;
            }
        }
        return changed;
    }

    public static bool CollapseStructStores(LoweringContext context)
    {
        bool changed = false;
        foreach (var block in context.Fn.Blocks)
        {
            for (int i = 0; i < block.Stmts.Count; i++)
            {
                if (block.Stmts[i] is not StoreStmt { IsLValue: true, Address: FieldAccess firstLeaf } firstStore) continue;
                var container = firstLeaf.Object;
                var containerType = TypeOf(context, container);
                if (containerType.Ref is not { TypeDef: >= 0 } containerRef || !containerRef.IsValueType) continue;
                var layout = context.Model.Layout(containerRef);
                var members = layout.Instance;
                if (members.Count < 2 || members.Count > 8 || i + members.Count > block.Stmts.Count) continue;

                Expr? source = null;
                bool ok = true;
                var seen = new bool[members.Count];
                for (int k = 0; k < members.Count && ok; k++)
                {
                    if (block.Stmts[i + k] is not StoreStmt { IsLValue: true, Address: FieldAccess fieldAccess } store || !fieldAccess.Object.Equals(container)) { ok = false; break; }
                    int member = members.FindIndex(slot => slot.FieldIndex == fieldAccess.FieldIndex);
                    if (member < 0 || seen[member]) { ok = false; break; }
                    seen[member] = true;

                    var stored = store.Value is VarRef { Var.Def: Assign { Value: FieldAccess } fieldAssign } ? fieldAssign.Value : store.Value;
                    Expr? candidate = stored switch
                    {
                        StructPart structPart when structPart.Index == member => structPart.Struct,
                        FieldAccess valueField when valueField.FieldIndex == members[member].FieldIndex => valueField.Object,
                        _ => null,
                    };
                    if (candidate is null || (source is not null && !source.Equals(candidate))) { ok = false; break; }
                    source = candidate;
                }
                if (!ok || source is null || source.Equals(container)) continue;
                var whole = new StoreStmt(container, source, layout.Size, false) { IsLValue = true, Addr = firstStore.Addr, Block = block };
                block.Stmts.RemoveRange(i, members.Count);
                block.Stmts.Insert(i, whole);
                changed = true;
            }
        }
        return changed;
    }

    internal static bool StoresToOtherLocal(LoweringContext context, Stmt statement, Load source)
    {
        if (statement is not StoreStmt { IsLValue: true, Address: FieldAccess { Object: VarRef { Var: var target } } } store || ExprUtil.HasCall(store.Value)) return false;
        if (Simplify.Fold(source.Addr) is not StackAddr from || context.Locals.FirstOrDefault(local => local.Var == target) is not { } written) return false;
        return from.Offset + source.Bytes <= written.Offset || written.Offset + written.Size <= from.Offset;
    }

    public static bool LowerBlockCopies(LoweringContext context)
    {
        bool changed = false;
        foreach (var block in context.Fn.Blocks)
        {
            for (int i = 0; i < block.Stmts.Count; i++)
            {
                if (block.Stmts[i] is not StoreStmt { IsLValue: false, Bytes: 8 or 16, Value: VarRef { Var: var variable } } store || (!store.IsFloat && store.Bytes != 8)) continue;
                if (variable.Def is not Assign { Value: Load load } definition || load.IsFloat != store.IsFloat || load.Bytes != store.Bytes) continue;
                int defAt = definition.Block == block ? block.Stmts.IndexOf(definition) : -1;
                bool clear = store.IsFloat && defAt >= 0 && defAt < i;
                for (int k = defAt + 1; k < i && clear; k++) clear = block.Stmts[k] is Assign assign && !ExprUtil.HasCall(assign.Value) || StoresToOtherLocal(context, block.Stmts[k], load);
                if (CountUses(context.Fn, variable) != 1) continue;
                if (!clear)
                {
                    if (SplitCopiedLoad(context, block, store, definition, load)) changed = true;
                    continue;
                }

                var sourceTerms = TermsOf(context, load.Addr);
                var destinationTerms = TermsOf(context, store.Address);
                var fields = CopiedFields(context, destinationTerms, store.Bytes) ?? CopiedFields(context, sourceTerms, store.Bytes);
                if (fields is null)
                {
                    if (Simplify.Fold(load.Addr) is StackAddr fromSlot && Simplify.Fold(store.Address) is StackAddr toSlot)
                    {
                        var words = new List<Stmt>();
                        for (int k = 0; k < store.Bytes; k += 4)
                            words.Add(new StoreStmt(new StackAddr(toSlot.Offset + k), new Load(new StackAddr(fromSlot.Offset + k), 4, false, true), 4, true) { Addr = store.Addr, Block = block });
                        block.Stmts.RemoveAt(i);
                        block.Stmts.InsertRange(i, words);
                        block.Stmts.Remove(definition);
                        i += words.Count - 2;
                        changed = true;
                    }
                    continue;
                }

                var copies = new List<Stmt>();
                bool ok = true;
                foreach (var (field, relative) in fields)
                {
                    bool isFloatField = field.IsFloat;
                    var sourceOffsetTerms = new AddressTerms { Constant = sourceTerms.Constant + relative };
                    sourceOffsetTerms.Terms.AddRange(sourceTerms.Terms);
                    var destinationOffsetTerms = new AddressTerms { Constant = destinationTerms.Constant + relative };
                    destinationOffsetTerms.Terms.AddRange(destinationTerms.Terms);
                    var sourceAccess = LowerAccess(context, sourceOffsetTerms, field.Size, isFloatField, false, isStore: false, allowPack: false);
                    var destinationAccess = LowerAccess(context, destinationOffsetTerms, field.Size, isFloatField, false, isStore: true, allowPack: false);
                    if (sourceAccess is null && destinationAccess is null) { ok = false; break; }

                    sourceAccess ??= new Load(sourceTerms.Terms.Count == 0 ? new Const(sourceTerms.Constant + relative) : AddOffset(load.Addr, relative), field.Size, false, isFloatField);
                    Expr destinationAddress = destinationAccess ?? AddOffset(store.Address, relative);
                    copies.Add(new StoreStmt(destinationAddress, sourceAccess, field.Size, isFloatField) { IsLValue = destinationAccess is not null, Addr = store.Addr, Block = block });
                }
                if (!ok) continue;
                block.Stmts.RemoveAt(i);
                block.Stmts.InsertRange(i, copies);
                block.Stmts.Remove(definition);
                i += copies.Count - 2;
                changed = true;
            }
        }
        return changed;
    }

    private static bool SplitCopiedLoad(LoweringContext context, Block block, StoreStmt store, Assign definition, Load load)
    {
        if (definition.Block is not { } loadBlock || loadBlock.Stmts.IndexOf(definition) is not (>= 0 and var defAt)) return false;
        var sourceTerms = TermsOf(context, load.Addr);
        var destinationTerms = TermsOf(context, store.Address);
        var fields = CopiedFields(context, destinationTerms, store.Bytes) ?? CopiedFields(context, sourceTerms, store.Bytes);
        if (fields is null) return false;
        var loads = new List<Stmt>();
        var stores = new List<Stmt>();
        foreach (var (field, relative) in fields)
        {
            var sourceOffsetTerms = new AddressTerms { Constant = sourceTerms.Constant + relative };
            sourceOffsetTerms.Terms.AddRange(sourceTerms.Terms);
            var destinationOffsetTerms = new AddressTerms { Constant = destinationTerms.Constant + relative };
            destinationOffsetTerms.Terms.AddRange(destinationTerms.Terms);
            var sourceAccess = LowerAccess(context, sourceOffsetTerms, field.Size, field.IsFloat, false, isStore: false, allowPack: false);
            var destinationAccess = LowerAccess(context, destinationOffsetTerms, field.Size, field.IsFloat, false, isStore: true, allowPack: false);
            if (sourceAccess is null || destinationAccess is null) return false;
            var part = new Var(field.IsFloat ? RegClass.Float : RegClass.Int, definition.Dst.Reg, definition.Dst.Version) { Bits = Math.Max(32, field.Size * 8) };
            var partLoad = new Assign(part, sourceAccess) { Addr = definition.Addr, Block = loadBlock };
            part.Def = partLoad;
            loads.Add(partLoad);
            stores.Add(new StoreStmt(destinationAccess, new VarRef(part), field.Size, field.IsFloat) { IsLValue = true, Addr = store.Addr, Block = block });
        }
        loadBlock.Stmts.RemoveAt(defAt);
        loadBlock.Stmts.InsertRange(defAt, loads);
        int at = block.Stmts.IndexOf(store);
        block.Stmts.RemoveAt(at);
        block.Stmts.InsertRange(at, stores);
        return true;
    }

    private static AddressTerms TermsOf(LoweringContext context, Expr address)
    {
        var terms = Decompose(address);
        if (terms.Terms.Count == 1 && terms.Terms[0].Coeff == 1 && terms.Terms[0].Expr is StackAddr stackAddress && LocalCovering(context, stackAddress.Offset + terms.Constant, 1, out int relative) is { } local)
        {
            var offsetTerms = new AddressTerms { Constant = relative };
            offsetTerms.Terms.Add((new VarRef(local.Var), 1));
            return offsetTerms;
        }
        return terms;
    }

    private static Expr AddOffset(Expr address, int relative) => relative == 0 ? address : new Bin(BinOp.Add, address, new Const(relative), 64);

    private static int CountUses(IrFunction function, Var variable)
    {
        int count = 0;
        foreach (var block in function.Blocks)
        {
            foreach (var statement in block.Stmts) foreach (var operand in statement.Operands()) ExprUtil.Visit(operand, expression => { if (expression is VarRef reference && reference.Var == variable) count++; });
            foreach (var phi in block.Phis) foreach (var input in phi.Inputs.Values) ExprUtil.Visit(input, inputExpression => { if (inputExpression is VarRef inputReference && inputReference.Var == variable) count++; });
        }
        return count;
    }

    private readonly record struct CopyPart(int Size, bool IsFloat);

    private static List<(CopyPart Field, int Rel)>? CopiedFields(LoweringContext context, AddressTerms terms, int bytes)
    {
        (Expr Expr, long Coeff)? receiver = null;
        foreach (var term in terms.Terms)
            if (term.Coeff == 1 && IsObjectLike(TypeOf(context, term.Expr))) { receiver = term; break; }
        if (receiver is null || terms.Terms.Count != 1) return null;
        var typeReference = TypeOf(context, receiver.Value.Expr).Ref;
        if (typeReference is null || typeReference.TypeDef < 0 || typeReference.Code is not (Et.Class or Et.ValueType or Et.GenericInst)) return null;
        int start = (int)terms.Constant, end = start + bytes;
        var result = new List<(CopyPart, int)>();
        if (!CollectLeaves(context, context.Model.Layout(typeReference), 0, start, end, result, 0)) return null;
        return result.Count == 0 ? null : result;
    }

    private static bool CollectLeaves(LoweringContext context, TypeLayout layout, int baseOffset, int start, int end, List<(CopyPart, int)> accumulator, int depth)
    {
        if (depth > 4) return false;
        foreach (var field in layout.Instance)
        {
            int absoluteOffset = baseOffset + field.Offset;
            if (field.Size <= 0 || absoluteOffset + field.Size <= start || absoluteOffset >= end) continue;
            bool inside = absoluteOffset >= start && absoluteOffset + field.Size <= end;
            bool isStruct = (field.Type.Code == Et.ValueType || field.Type.Code == Et.GenericInst) && field.Type.IsValueType && field.Type.TypeDef >= 0 && !context.P.Types[field.Type.TypeDef].IsEnum;
            if (inside)
            {
                if (field.Size is not (1 or 2 or 4 or 8) && !isStruct) return false;
                accumulator.Add((new CopyPart(field.Size, field.Type.Code is Et.R4 or Et.R8), absoluteOffset - start));
            }
            else if (isStruct)
            {
                if (!CollectLeaves(context, context.Model.Layout(field.Type), absoluteOffset, start, end, accumulator, depth + 1)) return false;
            }
            else return false;
        }
        return true;
    }

    public static bool ResolveVirtualCalls(LoweringContext context)
    {
        bool changed = false;
        foreach (var block in new Cfg(context.Fn).Rpo)
        {
            for (int i = 0; i < block.Stmts.Count; i++)
            {
                if (block.Stmts[i] is not CallStmt { Resolved: false, Target: IndirectTarget indirectTarget } callStatement) continue;
                var target = See(indirectTarget.Address);
                int? methodIndex = null;
                if (target is Load { Addr: InterfaceInvokeData iid, Bytes: 8 })
                {
                    int typeDef = context.P.TypeTable.Get(iid.InterfaceType).TypeDef;
                    methodIndex = MethodWithSlot(context, typeDef, iid.Slot, interfaceOnly: true);
                }
                else if (target is Load { Addr: var virtualAddress, Bytes: 8 })
                {
                    var terms = Decompose(virtualAddress);

                    if (terms.Terms.Count == 1 && terms.Terms[0].Coeff == 1 && VtableObject(context, terms.Terms[0].Expr) is { } objectAddress
                        && terms.Constant >= context.Env.Class.VtableStart && (terms.Constant - context.Env.Class.VtableStart) % 16 == 0)
                    {
                        var recvType = TypeOf(context, objectAddress);
                        int slot = (int)((terms.Constant - context.Env.Class.VtableStart) / 16);
                        if (recvType.Ref is { TypeDef: >= 0 } receiverRef) methodIndex = MethodWithSlot(context, receiverRef.TypeDef, slot, interfaceOnly: false);
                    }
                }
                if (methodIndex is null && TryResolveDelegateInvoke(context, block, i, callStatement, indirectTarget)) { changed = true; continue; }
                if (methodIndex is not { } resolvedIndex) continue;

                var signature = SigFor(context, resolvedIndex, null, callStatement.RegArgs.Count > 0 ? callStatement.RegArgs[0] : null);
                var slots = context.Model.AssignArguments(signature);
                var arguments = BuildArgs(context, callStatement, signature, slots);
                var call = new CallExpr(new VirtualTarget(resolvedIndex, context.P.Types[signature.DeclaringType].IsInterface), arguments, ReturnBits(context, signature));
                FinishCall(context, block, i, callStatement, call, signature.Return);
                changed = true;
            }
        }
        return changed;
    }

    private static Expr DefValue(Expr expression) => expression is VarRef { Var.Def: Assign assign } ? assign.Value : expression;

    internal static Expr? VtableObject(LoweringContext context, Expr expression)
    {
        if (expression is Load { Bytes: 8, Addr: var direct }) return direct;
        if (expression is not VarRef { Var.PhiDef: { } classPhi } || classPhi.Inputs.Count == 0) return null;

        var receivers = new Dictionary<Block, Expr>();
        foreach (var (predecessor, input) in classPhi.Inputs)
        {
            if (input is not VarRef { Var.Def: Assign { Value: Load { Bytes: 8, Addr: var receiver } } }) return null;
            receivers[predecessor] = receiver;
        }
        if (receivers.Values.Distinct().Count() == 1) return receivers.Values.First();

        var block = context.Fn.Blocks.FirstOrDefault(b => b.Phis.Contains(classPhi));
        var receiverPhi = block?.Phis.FirstOrDefault(phi => receivers.All(r => phi.Inputs.TryGetValue(r.Key, out var value) && value.Equals(r.Value)));
        return receiverPhi is null ? null : new VarRef(receiverPhi.Dst);
    }

    private static bool TryResolveDelegateInvoke(LoweringContext context, Block block, int index, CallStmt callStatement, IndirectTarget indirectTarget)
    {
        if (DefValue(indirectTarget.Address) is not FieldAccess fieldAccess || context.P.Meta.GetString(context.P.Meta.Fields[fieldAccess.FieldIndex].NameIndex) != "invoke_impl") return false;
        var delegateType = TypeOf(context, fieldAccess.Object).Ref;
        if (delegateType is null || delegateType.TypeDef < 0 || !context.Model.Ancestors(delegateType.TypeDef).Any(t => context.Model.IsSystemType(t, "MulticastDelegate"))) return false;
        int invoke = context.Env.FindMethod(delegateType.TypeDef, "Invoke");
        if (invoke < 0) return false;
        var signature = context.Model.SigInstantiated(invoke, delegateType.Args);
        var slots = context.Model.AssignArguments(signature);
        var arguments = BuildArgs(context, callStatement, signature, slots);
        arguments[0] = fieldAccess.Object;
        FinishCall(context, block, index, callStatement, new CallExpr(new VirtualTarget(invoke, false), arguments, ReturnBits(context, signature)), signature.Return);
        return true;
    }

    private static int? MethodWithSlot(LoweringContext context, int typeDef, int slot, bool interfaceOnly)
    {
        if (typeDef < 0) return null;
        foreach (int ancestor in context.Model.Ancestors(typeDef))
        {
            var ancestorDef = context.P.Meta.Types[ancestor];
            for (int k = 0; k < ancestorDef.MethodCount; k++)
            {
                int methodIndex = ancestorDef.MethodStart + k;
                var def = context.P.Meta.Methods[methodIndex];
                if (def.Slot == slot && (def.Flags & 0x40) != 0) return methodIndex;
            }
            if (interfaceOnly) break;
        }
        return null;
    }

    public static void FinishIndirectCalls(LoweringContext context)
    {
        foreach (var block in new Cfg(context.Fn).Rpo)
        {
            for (int i = 0; i < block.Stmts.Count; i++)
            {
                if (block.Stmts[i] is not CallStmt { Resolved: false, Target: IndirectTarget indirectTarget } callStatement) continue;
                var arguments = GuessArgs(context, callStatement);
                FinishCall(context, block, i, callStatement, new CallExpr(indirectTarget, arguments), null);
            }
        }
    }

    public static bool MergeConstructors(LoweringContext context)
    {
        bool changed = false;
        foreach (var block in context.Fn.Blocks)
        {
            for (int i = 0; i < block.Stmts.Count; i++)
            {
                if (block.Stmts[i] is not Assign { Value: NewObject newObject } alloc) continue;
                var variable = alloc.Dst;

                for (int j = i + 1; j < block.Stmts.Count; j++)
                {
                    var statement = block.Stmts[j];
                    if (statement is ExprStmt { Value: CallExpr { Target: ManagedTarget managedTarget } callExpression } && callExpression.Args.Count > 0 && callExpression.Args[0] is VarRef receiverReference && receiverReference.Var == variable
                        && context.P.Methods[managedTarget.MethodIndex].Name == ".ctor")
                    {
                        alloc.Value = new NewWithCtor(newObject.TypeIndex, managedTarget.MethodIndex, callExpression.Args.Skip(1).ToList());
                        block.Stmts.RemoveAt(j);
                        changed = true;
                        break;
                    }

                    bool uses = false;
                    foreach (var operand in statement.Operands()) ExprUtil.Visit(operand, node => { if (node is VarRef reference && reference.Var == variable) uses = true; });
                    if (uses) break;
                }
            }
        }
        return changed;
    }
}
