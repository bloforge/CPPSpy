namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    public static void ForwardStackStores(LoweringContext context)
    {
        var controlFlowGraph = new Cfg(context.Fn);
        var exits = new Dictionary<Block, Dictionary<(long Off, int Bytes), (Expr Value, bool IsFloat)>>();
        foreach (var block in controlFlowGraph.Rpo.Concat(context.Fn.Blocks.Except(controlFlowGraph.Rpo)).ToList())
        {
            DecompileBudget.Check();
            var known = EntryStores(block, exits);
            exits[block] = known;
            foreach (var statement in block.Stmts)
            {
                statement.MapExprs(e => ExprUtil.Map(e, node =>
                {
                    if (node is Load { Addr: StackAddr b } m && known.TryGetValue((b.Offset, m.Bytes), out var bits) && bits.IsFloat != m.IsFloat && ReinterpretConstant(bits.Value, m.Bytes, m.IsFloat, m.Signed) is { } reinterpreted) return reinterpreted;
                    if (node is Load { Addr: StackAddr a } l && known.TryGetValue((a.Offset, l.Bytes), out var k) && k.IsFloat == l.IsFloat)
                    {
                        if (l.IsFloat) return k.Value;
                        Expr narrowed = l.Bytes == 8 ? k.Value : new Trunc(k.Value, l.Bytes * 8);
                        return l.Bytes == 8 ? narrowed : new Ext(l.Signed, l.Bytes * 8, narrowed);
                    }
                    return node;
                }));

                switch (statement)
                {
                    case StoreStmt { Address: StackAddr stackAddress } st:
                        foreach (var key in known.Keys.ToList())
                            if (key.Off < stackAddress.Offset + st.Bytes && stackAddress.Offset < key.Off + key.Bytes) known.Remove(key);
                        known[(stackAddress.Offset, st.Bytes)] = (st.Value, st.IsFloat);
                        break;
                    case StoreStmt or AsmStmt:
                        known.Clear();
                        break;
                    case CallStmt or ExprStmt or Assign { Value: CallExpr }:
                        if (statement.Operands().Any(op => MentionsStackAddress(op))) known.Clear();
                        break;
                }
            }
        }

        for (int round = 0; round < 8; round++)
        {
            var reads = new List<(long Off, int Bytes)>();
            var escapes = new List<long>();
            void Walk(Expr expression)
            {
                if (expression is Load { Addr: StackAddr la } ld) { reads.Add((la.Offset, ld.Bytes)); return; }
                if (expression is StackAddr esc) { escapes.Add(esc.Offset); return; }
                foreach (var child in ExprUtil.Children(expression)) Walk(child);
            }
            foreach (var scanBlock in context.Fn.Blocks)
                foreach (var scanStatement in scanBlock.Stmts)
                {
                    if (scanStatement is StoreStmt { Address: StackAddr } st2) { Walk(st2.Value); continue; }
                    foreach (var operand in scanStatement.Operands()) Walk(operand);
                }
            bool removed = false;
            foreach (var removeBlock in context.Fn.Blocks)
            {
                removed |= removeBlock.Stmts.RemoveAll(s =>
                    s is StoreStmt { Address: StackAddr sa } st
                    && !reads.Any(r => r.Off < sa.Offset + st.Bytes && sa.Offset < r.Off + r.Bytes)
                    && !escapes.Any(e => IsClearing(st.Value) ? sa.Offset >= e && sa.Offset < e + 16 : sa.Offset + st.Bytes > e && sa.Offset < e + 128)
                    && !context.Locals.Any(l => sa.Offset < l.Offset + l.Size && l.Offset < sa.Offset + st.Bytes)) > 0;
            }
            if (!removed) break;
        }
    }

    private static Dictionary<(long Off, int Bytes), (Expr Value, bool IsFloat)> EntryStores(Block block, Dictionary<Block, Dictionary<(long Off, int Bytes), (Expr Value, bool IsFloat)>> exits)
    {
        var entry = new Dictionary<(long Off, int Bytes), (Expr Value, bool IsFloat)>();
        if (block.Preds.Count == 0 || block.Handler != HandlerKind.None || block.Preds.Any(p => p.Unwind == block || !exits.ContainsKey(p))) return entry;
        foreach (var (key, fact) in exits[block.Preds[0]])
            if (IsStableValue(fact.Value) && block.Preds.All(p => exits[p].TryGetValue(key, out var other) && other.IsFloat == fact.IsFloat && other.Value.Equals(fact.Value))) entry[key] = fact;
        return entry;
    }

    private static bool IsStableValue(Expr value)
    {
        if (!Optimizer.IsTrivial(value)) return false;
        bool stable = true;
        ExprUtil.Visit(value, node => { if (node is VarRef { Var.IsMutable: true } or Undef) stable = false; });
        return stable;
    }

    internal static Expr? ReinterpretConstant(Expr value, int bytes, bool isFloat, bool signed) => (Simplify.Fold(value), bytes) switch
    {
        (Const constant, 4) when isFloat => new FConst(BitConverter.Int32BitsToSingle((int)constant.Value), false),
        (Const constant, 8) when isFloat => new FConst(BitConverter.Int64BitsToDouble(constant.Value), true),
        (FConst { IsDouble: false } single, 4) when !isFloat => new Ext(signed, 32, new Const(BitConverter.SingleToInt32Bits((float)single.Value) & 0xFFFFFFFFL, 32)),
        (FConst { IsDouble: true } wide, 8) when !isFloat => new Const(BitConverter.DoubleToInt64Bits(wide.Value)),
        _ => null,
    };

    private static bool IsClearing(Expr value) => Simplify.Fold(value) is Const { Value: 0 } or FConst { Value: 0 } or Undef;

    private static bool MentionsStackAddress(Expr expression)
    {
        bool found = false;
        ExprUtil.Visit(See(expression), n => { if (n is StackAddr or AddrOf) found = true; });
        return found;
    }
}
