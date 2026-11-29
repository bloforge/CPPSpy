namespace CppSpy.Core.Decompiler;

public static class StackFrame
{
    private const int EscapeExtent = 128;

    public static void Run(IrFunction function)
    {
        RemoveCalleeSaves(function);
        PromoteSlots(function);
    }

    private static bool IsCalleeSaved(Var variable) =>
        (variable.Class == RegClass.Int && variable.Reg is >= 19 and <= 30) || (variable.Class == RegClass.Float && variable.Reg is >= 8 and <= 15);

    private static void RemoveCalleeSaves(IrFunction function)
    {
        var written = new HashSet<Var>();
        var saves = new Dictionary<long, (Var Reg, int Bytes, StoreStmt Store)>();
        var entry = function.Entry;

        foreach (var statement in entry.Stmts)
        {
            if (statement is StoreStmt { Address: StackAddr entryAddress } entryStore && SavedRegister(entryStore.Value) is { } register && IsCalleeSaved(register) && !written.Contains(register))
            {
                if (!saves.ContainsKey(entryAddress.Offset)) saves[entryAddress.Offset] = (register, entryStore.Bytes, entryStore);
            }
            foreach (var definition in statement.Defs()) written.Add(definition);
            if (statement is CallStmt) break;
        }
        if (saves.Count == 0) return;

        var stores = new Dictionary<long, int>();
        var reloads = new Dictionary<long, List<(Block B, Assign A)>>();
        var bad = new HashSet<long>();
        foreach (var block in function.Blocks)
        {
            foreach (var blockStatement in block.Stmts)
            {
                switch (blockStatement)
                {
                    case StoreStmt { Address: StackAddr storeAddress } blockStore:
                        if (saves.TryGetValue(storeAddress.Offset, out var savedStore))
                        {
                            if (blockStore == savedStore.Store) stores[storeAddress.Offset] = stores.GetValueOrDefault(storeAddress.Offset) + 1;
                            else bad.Add(storeAddress.Offset);
                        }
                        else foreach (var savedOffset in saves.Keys) if (Overlaps(storeAddress.Offset, blockStore.Bytes, savedOffset, saves[savedOffset].Bytes)) bad.Add(savedOffset);
                        break;
                    case Assign { Value: Load { Addr: StackAddr loadAddress } load } assign when saves.TryGetValue(loadAddress.Offset, out var savedSlot):
                        if (assign.Dst.Class == savedSlot.Reg.Class && assign.Dst.Reg == savedSlot.Reg.Reg && load.Bytes == savedSlot.Bytes)
                        {
                            if (!reloads.TryGetValue(loadAddress.Offset, out var list)) reloads[loadAddress.Offset] = list = new();
                            list.Add((block, assign));
                        }
                        else bad.Add(loadAddress.Offset);
                        break;
                    default:
                        foreach (var operand in blockStatement.Operands())
                            ExprUtil.Visit(operand, node =>
                            {
                                if (node is Load { Addr: StackAddr scanLoadAddress } scanLoad)
                                    foreach (var loadOffset in saves.Keys) if (Overlaps(scanLoadAddress.Offset, scanLoad.Bytes, loadOffset, saves[loadOffset].Bytes)) bad.Add(loadOffset);
                                if (node is StackAddr scanAddress && !(blockStatement is Assign { Dst.Class: RegClass.Int, Dst.Reg: 29 }))
                                    foreach (var escapedOffset in saves.Keys) if (scanAddress.Offset <= escapedOffset && escapedOffset < scanAddress.Offset + 16 && !(scanAddress.Offset < escapedOffset - 15)) bad.Add(escapedOffset);
                            });
                        break;
                }
            }
        }

        foreach (var (slotOffset, (savedRegister, _, store)) in saves)
        {
            if (bad.Contains(slotOffset)) continue;
            store.Block!.Stmts.Remove(store);
            if (reloads.TryGetValue(slotOffset, out var list))
                foreach (var (reloadBlock, reloadAssign) in list)
                    reloadBlock.Stmts.Remove(reloadAssign);
        }
    }

    private static Var? SavedRegister(Expr value) => value switch
    {
        VarRef directReference when directReference.Var.IsArch => directReference.Var,
        Trunc { A: VarRef truncatedReference } when truncatedReference.Var.IsArch => truncatedReference.Var,
        _ => null,
    };

    private static bool Overlaps(long firstOffset, int firstBytes, long secondOffset, int secondBytes) => firstOffset < secondOffset + secondBytes && secondOffset < firstOffset + firstBytes;

    private sealed class Slot
    {
        public long Offset;
        public int Bytes;
        public bool IsFloat;
        public bool Conflict;
        public int Accesses;
    }

    private static void PromoteSlots(IrFunction function)
    {
        readSlots.Clear();
        var slots = new Dictionary<long, Slot>();
        var escapes = new List<long>();
        var hinted = new HashSet<long>();

        void Access(long offset, int bytes, bool isFloat)
        {
            if (!slots.TryGetValue(offset, out var accessSlot)) slots[offset] = accessSlot = new Slot { Offset = offset, Bytes = bytes, IsFloat = isFloat };
            else if (accessSlot.Bytes != bytes || accessSlot.IsFloat != isFloat) accessSlot.Conflict = true;
            accessSlot.Accesses++;
        }

        foreach (var block in function.Blocks)
        {
            foreach (var statement in block.Stmts)
            {
                switch (statement)
                {
                    case StoreStmt { Address: StackAddr storeAddress } store:
                        Access(storeAddress.Offset, store.Bytes, store.IsFloat);
                        if (store.CallArgHint) hinted.Add(storeAddress.Offset);
                        ScanEscapes(store.Value, escapes, function);
                        continue;
                    case Assign { Dst.Class: RegClass.Int, Dst.Reg: 29, Value: StackAddr framePointer } when function.FramePointer == framePointer.Offset:
                        continue;
                }
                foreach (var operand in statement.Operands()) ScanOperand(operand, statement, slots, escapes, function, Access);
            }
        }

        var ordered = slots.Values.OrderBy(s => s.Offset).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            for (int j = i + 1; j < ordered.Count && ordered[j].Offset < ordered[i].Offset + ordered[i].Bytes; j++)
            {
                ordered[i].Conflict = true;
                ordered[j].Conflict = true;
            }
        }
        foreach (var conflictSlot in ordered)
            foreach (long escape in escapes)
                if (conflictSlot.Offset + conflictSlot.Bytes > escape && conflictSlot.Offset < escape + EscapeExtent) conflictSlot.Conflict = true;

        foreach (var hintedSlot in ordered) if (hinted.Contains(hintedSlot.Offset) && !readSlots.Contains(hintedSlot.Offset)) hintedSlot.Conflict = true;
        var promoted = ordered.Where(s => !s.Conflict && s.Bytes is 1 or 2 or 4 or 8).ToDictionary(s => s.Offset);
        if (promoted.Count == 0) return;

        Var VarFor(Slot slot) => function.Arch(RegClass.Stack, (int)slot.Offset);
        foreach (var promotedSlot in promoted.Values) VarFor(promotedSlot).Bits = promotedSlot.IsFloat ? Math.Max(32, promotedSlot.Bytes * 8) : 64;

        Expr Rewrite(Expr expression) => ExprUtil.Map(expression, n =>
        {
            if (n is Load { Addr: StackAddr loadAddress } load && promoted.TryGetValue(loadAddress.Offset, out var loadSlot) && loadSlot.Bytes == load.Bytes && loadSlot.IsFloat == load.IsFloat)
            {
                Expr reference = new VarRef(VarFor(loadSlot));
                if (loadSlot.IsFloat) return reference;

                return loadSlot.Bytes == 8 ? reference : new Ext(load.Signed, loadSlot.Bytes * 8, reference);
            }
            return n;
        });

        foreach (var rewriteBlock in function.Blocks)
        {
            for (int i = 0; i < rewriteBlock.Stmts.Count; i++)
            {
                var rewriteStatement = rewriteBlock.Stmts[i];
                if (rewriteStatement is StoreStmt { Address: StackAddr promotedAddress } store && promoted.TryGetValue(promotedAddress.Offset, out var storeSlot))
                {
                    var value = Rewrite(store.Value);
                    if (!storeSlot.IsFloat && storeSlot.Bytes < 8) value = new Trunc(value, storeSlot.Bytes * 8);
                    var assign = new Assign(VarFor(storeSlot), value) { Addr = rewriteStatement.Addr, Block = rewriteBlock };
                    rewriteBlock.Stmts[i] = assign;
                }
                else rewriteStatement.MapExprs(Rewrite);
            }
        }
    }

    [ThreadStatic] private static HashSet<long>? _readSlots;
    private static HashSet<long> readSlots => _readSlots ??= new HashSet<long>();

    private static void ScanOperand(Expr operand, Stmt owner, Dictionary<long, Slot> slots, List<long> escapes, IrFunction fn, Action<long, int, bool> access)
    {
        void Walk(Expr expression)
        {
            switch (expression)
            {
                case Load { Addr: StackAddr accessedAddress } accessedLoad:
                    access(accessedAddress.Offset, accessedLoad.Bytes, accessedLoad.IsFloat);
                    readSlots.Add(accessedAddress.Offset);
                    return;
                case StackAddr stackAddress:
                    escapes.Add(stackAddress.Offset);
                    return;
            }
            switch (expression)
            {
                case Bin binary: Walk(binary.A); Walk(binary.B); break;
                case Un unary: Walk(unary.A); break;
                case Trunc truncate: Walk(truncate.A); break;
                case Ext extend: Walk(extend.A); break;
                case FBin floatBinary: Walk(floatBinary.A); Walk(floatBinary.B); break;
                case FUn floatUnary: Walk(floatUnary.A); break;
                case Cvt convert: Walk(convert.A); break;
                case Load load: Walk(load.Addr); break;
                case Select selectExpression: Walk(selectExpression.Cond); Walk(selectExpression.IfTrue); Walk(selectExpression.IfFalse); break;
                case Intrinsic intrinsic: foreach (var argument in intrinsic.Args) Walk(argument); break;
                case FlagsSub flagsSub: Walk(flagsSub.A); Walk(flagsSub.B); break;
                case FlagsAdd flagsAdd: Walk(flagsAdd.A); Walk(flagsAdd.B); break;
                case FlagsTest flagsTest: Walk(flagsTest.A); Walk(flagsTest.B); break;
                case FlagsFloat flagsFloat: Walk(flagsFloat.A); Walk(flagsFloat.B); break;
                case FlagsSelect flagsSelect: Walk(flagsSelect.Cond); Walk(flagsSelect.IfTrue); Walk(flagsSelect.IfFalse); break;
                case Cmp compare: Walk(compare.A); Walk(compare.B); break;
                case CcOf conditionOf: Walk(conditionOf.Flags); break;
            }
        }

        if (operand is StackAddr framePointer && fn.FramePointer == framePointer.Offset && owner is StoreStmt) return;
        Walk(operand);
    }

    private static void ScanEscapes(Expr value, List<long> escapes, IrFunction fn)
    {
        if (value is StackAddr framePointer && fn.FramePointer == framePointer.Offset) return;
        ExprUtil.Visit(value, node => { if (node is StackAddr stackAddress) escapes.Add(stackAddress.Offset); });
    }
}
