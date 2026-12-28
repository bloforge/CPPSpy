using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Decompiler;

public interface ILiftContext
{
    bool IsNoReturn(ulong addr);

    bool IsFunctionStart(ulong addr);
}

public sealed class DefaultLiftContext : ILiftContext
{
    public static readonly DefaultLiftContext Instance = new();
    public bool IsNoReturn(ulong addr) => false;
    public bool IsFunctionStart(ulong addr) => false;
}

public sealed partial class Lifter
{
    public const ulong MaxFunctionBytes = 200_000;
    public const string ExceptionName = "__exception";
    public const string SelectorName = "__exception_selector";

    private readonly BinaryImage _image;
    private readonly ILiftContext _ctx;

    public Lifter(BinaryImage image, ILiftContext? liftContext = null)
    {
        _image = image;
        _ctx = liftContext ?? DefaultLiftContext.Instance;
    }

    private IrFunction _fn = null!;
    private ulong _start, _end;
    private uint[] _words = Array.Empty<uint>();
    private Dictionary<ulong, Block> _blockAt = new();
    private Block _cur = null!;
    private long _spOffset;
    private bool _spKnown;
    private long? _fpOffset;
    private Dictionary<Block, long> _entrySp = new();
    private string? _failure;
    private int _tempCounter;
    private List<Analysis.ExceptionTable.Region> _handlers = new();

    private Var NewTemp() => _fn.Arch(RegClass.Int, 100 + _tempCounter++);

    public Result<IrFunction> Lift(ulong addr, ulong size)
    {
        if (size < 4) return Result<IrFunction>.Fail($"function at 0x{addr:X} is empty");
        if (_image.ReadAt(addr, (int)Math.Min(size, int.MaxValue)) is not { } mem) return Result<IrFunction>.Fail($"0x{addr:X} is not mapped");
        int n = mem.Length / 4;
        _words = new uint[n];
        for (int i = 0; i < n; i++) _words[i] = BinaryPrimitives.ReadUInt32LittleEndian(mem.Span[(i * 4)..]);
        _start = addr;
        _end = addr + (ulong)n * 4;
        _fn = new IrFunction { Addr = addr, End = _end };
        _blockAt = new Dictionary<ulong, Block>();
        _entrySp = new Dictionary<Block, long>();
        _fpOffset = FindFramePointer();
        _fn.FramePointer = _fpOffset;

        _failure = null;
        _tempCounter = 0;
        _handlers = _image.FunctionAt(addr) is { } owner && owner.Addr == addr
            ? Analysis.ExceptionTable.Read(_image, owner).Where(r => InFunction(r.Handler) && r.Start < r.End).ToList()
            : new List<Analysis.ExceptionTable.Region>();
        BuildBlocks();
        LiftBlocks();
        if (_failure is not null) return Result<IrFunction>.Fail(_failure);
        ResolveJumpTables();
        FinalizeGraph();
        return Result<IrFunction>.Ok(_fn);
    }

    private uint WordAt(ulong pc) => _words[(int)((pc - _start) / 4)];
    private bool InFunction(ulong a) => a >= _start && a < _end && (a & 3) == 0;

    private void BuildBlocks()
    {
        var leaders = new SortedSet<ulong> { _start };
        for (int i = 0; i < _words.Length; i++)
        {
            ulong pc = _start + (ulong)i * 4;
            uint word = _words[i];
            if (A64.IsBl(word) || A64.IsBlr(word)) continue;
            if (A64.BranchTarget(pc, word) is { } t && InFunction(t)) leaders.Add(t);
            if (EndsBlock(word) && i + 1 < _words.Length) leaders.Add(pc + 4);
        }

        for (int i = 0; i < _words.Length - 1; i++)
        {
            uint w = _words[i];
            if (!A64.IsBl(w)) continue;
            ulong pc = _start + (ulong)i * 4;
            if (A64.BranchTarget(pc, w) is { } t && _ctx.IsNoReturn(t)) leaders.Add(pc + 4);
        }

        foreach (var region in _handlers)
        {
            leaders.Add(region.Handler);
            for (ulong pc = Math.Max(region.Start, _start) & ~3UL; pc < region.End && pc + 4 < _end; pc += 4)
                if (IsCall(WordAt(pc))) leaders.Add(pc + 4);
        }

        foreach (ulong a in leaders)
        {
            var block = new Block(a);
            _blockAt[a] = block;
            _fn.Blocks.Add(block);
        }
        for (int i = 0; i < _fn.Blocks.Count; i++) _fn.Blocks[i].Index = i;
        AttachHandlers();
    }

    private static bool IsCall(uint word) => A64.IsBl(word) || A64.IsBlr(word);

    private void AttachHandlers()
    {
        if (_handlers.Count == 0) return;
        foreach (var region in _handlers)
        {
            var pad = _blockAt[region.Handler];
            var kind = region.IsCatch ? HandlerKind.Catch : HandlerKind.Cleanup;
            if (pad.Handler != HandlerKind.Catch) pad.Handler = kind;
        }
        Block? current = null;
        for (int i = 0; i < _words.Length; i++)
        {
            ulong pc = _start + (ulong)i * 4;
            if (_blockAt.TryGetValue(pc, out var leader)) current = leader;
            if (current is null || !IsCall(_words[i])) continue;
            foreach (var region in _handlers)
            {
                if (pc < region.Start || pc >= region.End) continue;
                current.Unwind = _blockAt[region.Handler];
                break;
            }
        }
    }

    private static bool EndsBlock(uint word) =>
        A64.IsB(word) || A64.IsBCond(word) || A64.IsCbzCbnz(word) || A64.IsTbzTbnz(word) || A64.IsBr(word) || A64.IsRet(word) || IsBrk(word);

    private static bool IsBrk(uint word) => (word & 0xFFE0001F) == 0xD4200000;

    private Block? BlockAt(ulong a) => _blockAt.GetValueOrDefault(a);

    private long? FindFramePointer()
    {
        long sp = 0;
        long? fp = null;
        bool inEntry = true;
        for (int i = 0; i < _words.Length; i++)
        {
            uint word = _words[i];
            uint op0 = (word >> 25) & 0xF;
            bool dp = op0 is 0b1000 or 0b1001 or 0b0101 or 0b1101;

            if (inEntry)
            {
                if (IsAddSubImm(word, out bool sub, out int rd, out int rn, out long imm, out _) && rd == 31 && rn == 31) sp += sub ? -imm : imm;
                else if (IsLdStPairWriteback(word, out long wb, out int baseReg) && baseReg == 31) sp += wb;
                else if (IsLdStImmWriteback(word, out long wb2, out int base2) && base2 == 31) sp += wb2;
            }

            if (dp && (int)(word & 0x1F) == 29 && (word & 0x3FE00410) != 0x3A400000)
            {
                if (inEntry && fp is null && IsAddSubImm(word, out bool s3, out int rd3, out int rn3, out long imm3, out bool fl3) && rd3 == 29 && rn3 == 31 && !fl3)
                    fp = sp + (s3 ? -imm3 : imm3);
                else return null;
            }
            if (EndsBlock(word)) inEntry = false;
        }
        return fp;
    }

    private void LiftBlocks()
    {
        var work = new Queue<Block>();
        _entrySp[_fn.Entry] = 0;
        work.Enqueue(_fn.Entry);
        var done = new HashSet<Block>();
        while (work.Count > 0)
        {
            DecompileBudget.Check();
            var block = work.Dequeue();
            if (!done.Add(block) || block.Stmts.Count > 0) continue;
            LiftBlock(block, work);
        }

        long last = 0;
        foreach (var leaderBlock in _fn.Blocks.ToList())
        {
            if (done.Contains(leaderBlock) || leaderBlock.Stmts.Count > 0) { last = _entrySp.GetValueOrDefault(leaderBlock); continue; }
            _entrySp.TryAdd(leaderBlock, last);
            LiftBlock(leaderBlock, new Queue<Block>());
            done.Add(leaderBlock);
        }
    }

    private void LiftBlock(Block block, Queue<Block> work)
    {
        _cur = block;
        _spOffset = _entrySp.GetValueOrDefault(block);
        _spKnown = true;
        int idx = (int)((block.Addr - _start) / 4);
        bool ended = false;
        if (block.Handler != HandlerKind.None)
        {
            Emit(new Assign(X(0), new Intrinsic(ExceptionName, new List<Expr>())), block.Addr);
            Emit(new Assign(X(1), new Intrinsic(SelectorName, new List<Expr>())), block.Addr);
        }
        for (int i = idx; i < _words.Length; i++)
        {
            ulong pc = _start + (ulong)i * 4;
            if (i != idx && _blockAt.ContainsKey(pc))
            {
                Terminate(new Jump(_blockAt[pc]) { Addr = pc - 4 });
                Flow(block, _blockAt[pc], work);
                ended = true;
                break;
            }

            uint word = _words[i];
            if (LiftInstruction(pc, word, work)) { ended = true; break; }
        }

        if (!ended)
        {
            Terminate(new Unreachable { Addr = _end, Reason = "falls off the end of the function" });
        }
        if (block.Unwind is { } pad) Flow(block, pad, work);
    }

    private void Flow(Block from, Block? to, Queue<Block> work)
    {
        if (to is null) return;
        if (!_entrySp.ContainsKey(to)) _entrySp[to] = _spOffset;
        work.Enqueue(to);
    }

    private void Emit(Stmt statement, ulong pc)
    {
        statement.Addr = pc;
        statement.Block = _cur;
        _cur.Stmts.Add(statement);
    }

    private void Terminate(Terminator terminator)
    {
        terminator.Block = _cur;
        _cur.Stmts.Add(terminator);
    }

    private Var X(int register) => _fn.Arch(RegClass.Int, register);
    private Var V(int register) => _fn.Arch(RegClass.Float, register);
    private Var Flags => _fn.Arch(RegClass.Flags, 0);

    private static Const Zero(int bits = 64) => new(0, bits);

    private Expr ReadInt(int register, bool wide)
    {
        if (register == 31) return Zero(wide ? 64 : 32);
        if (register == 29 && _fpOffset is { } fp) return wide ? new StackAddr(fp) : new Trunc(new StackAddr(fp), 32);
        return wide ? new VarRef(X(register)) : new Trunc(new VarRef(X(register)), 32);
    }

    private Expr ReadIntSp(int register, bool wide)
    {
        if (register == 31) return wide ? new StackAddr(_spOffset) : new Trunc(new StackAddr(_spOffset), 32);
        return ReadInt(register, wide);
    }

    private void WriteInt(ulong pc, int register, bool wide, Expr value)
    {
        if (register == 31) return;

        Expr v = wide ? value : (value.Bits == 32 ? new Ext(false, 32, value) : new Ext(false, 32, Narrow(value)));
        Emit(new Assign(X(register), v), pc);
    }

    private static Expr Narrow(Expr e) => e.Bits == 32 ? e : new Trunc(e, 32);

    private void WriteIntSp(ulong pc, int register, bool wide, Expr value)
    {
        if (register != 31) { WriteInt(pc, register, wide, value); return; }

        if (value is StackAddr stackAddress) { _spOffset = stackAddress.Offset; return; }
        _spKnown = false;
        _failure ??= $"stack pointer set to a computed value at 0x{pc:X} (dynamic stack allocation)";
    }

    private Expr ReadFloat(int register, int bits) => bits == 128 ? new VarRef(V(register)) : (bits == 64 ? new VarRef(V(register)) : new Trunc(new VarRef(V(register)), 32));

    private void WriteFloat(ulong pc, int register, Expr value) => Emit(new Assign(V(register), value), pc);

    private bool LiftInstruction(ulong pc, uint word, Queue<Block> work)
    {
        if (A64.IsRet(word))
        {
            Terminate(MakeReturn(pc));
            return true;
        }
        if (A64.IsB(word)) return LiftB(pc, word, work);
        if (A64.IsBl(word)) return LiftBl(pc, word, work);
        if (A64.IsBlr(word))
        {
            int rn = A64.Rn(word);
            var call = NewCall(new IndirectTarget(ReadInt(rn, true)), pc);
            Emit(call, pc);
            return false;
        }
        if (A64.IsBr(word)) return LiftBr(pc, word);
        if (A64.IsBCond(word)) return LiftBCond(pc, word, work);
        if (A64.IsCbzCbnz(word)) return LiftCbz(pc, word, work);
        if (A64.IsTbzTbnz(word)) return LiftTbz(pc, word, work);
        if (IsBrk(word))
        {
            Terminate(new Unreachable { Addr = pc, Reason = "brk" });
            return true;
        }
        if (IsHintOrBarrier(word)) return false;
        if ((word & 0xFFFFFFE0) == 0xD53BD040)
        {
            WriteInt(pc, (int)(word & 0x1F), true, new Intrinsic("thread_pointer", new List<Expr>()));
            return false;
        }

        uint op0 = (word >> 25) & 0xF;
        switch (op0)
        {
            case 0b1000 or 0b1001:
                if (LiftDpImm(pc, word)) return false;
                break;
            case 0b1010 or 0b1011:
                break;
            case 0b0100 or 0b0110 or 0b1100 or 0b1110:
                if (LiftLoadStore(pc, word) || LiftSimd(pc, word)) return false;
                break;
            case 0b0101 or 0b1101:
                if (LiftDpReg(pc, word)) return false;
                break;
            case 0b0111 or 0b1111:
                if (LiftFp(pc, word) || LiftSimd(pc, word)) return false;
                break;
        }

        Unlifted(pc, word);
        return false;
    }

    private static bool IsHintOrBarrier(uint word)
    {
        if ((word & 0xFFFFF01F) == 0xD503201F) return true;
        if ((word & 0xFFFFF0FF) == 0xD50330BF) return true;
        if ((word & 0xFFFFF0FF) == 0xD503309F) return true;
        if ((word & 0xFFFFF0FF) == 0xD50330DF) return true;
        if ((word & 0xFFFFF0FF) == 0xD503305F) return true;
        return false;
    }

    private void Unlifted(ulong pc, uint word)
    {
        _fn.Unliftable++;
        string text = DisassembleOne(pc, word);
        var asm = new AsmStmt(text);

        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F), rm = (int)((word >> 16) & 0x1F);
        bool maybeFp = ((word >> 26) & 1) == 1 || (((word >> 24) & 0xF) is 0xE or 0xF) || (((word >> 25) & 0xF) is 0b0111 or 0b1111);
        if (maybeFp)
        {
            asm.Reads.Add(new VarRef(V(rn)));
            asm.Reads.Add(new VarRef(V(rm)));
            asm.Reads.Add(new VarRef(V(rd)));
            if (rn != 31) asm.Reads.Add(new VarRef(X(rn)));
            asm.Writes.Add(V(rd));
        }
        else
        {
            if (rn != 31) asm.Reads.Add(new VarRef(X(rn)));
            if (rm != 31) asm.Reads.Add(new VarRef(X(rm)));
            if (rd != 31) { asm.Reads.Add(new VarRef(X(rd))); asm.Writes.Add(X(rd)); }
        }
        asm.Reads.Add(new VarRef(Flags));
        Emit(asm, pc);
    }

    private string DisassembleOne(ulong pc, uint word)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, word);
        var instruction = Arm64Disassembler.Disassemble(bytes, pc);
        return instruction.Count > 0 ? $"{instruction[0].Mnemonic} {instruction[0].OpStr}".Trim() : $".word 0x{word:x8}";
    }

    private bool LiftB(ulong pc, uint word, Queue<Block> work)
    {
        ulong t = A64.BranchTarget(pc, word)!.Value;
        if (InFunction(t) && BlockAt(t) is { } target)
        {
            Terminate(new Jump(target) { Addr = pc });
            Flow(_cur, target, work);
            return true;
        }

        var call = NewCall(new DirectTarget(t), pc);
        call.IsTailCall = true;
        call.NoReturn = _ctx.IsNoReturn(t);
        Emit(call, pc);
        if (call.NoReturn) Terminate(new Unreachable { Addr = pc, Reason = "tail call that does not return" });
        else Terminate(MakeReturn(pc));
        return true;
    }

    private bool LiftBl(ulong pc, uint word, Queue<Block> work)
    {
        ulong t = A64.BranchTarget(pc, word)!.Value;
        var call = NewCall(new DirectTarget(t), pc);
        Emit(call, pc);
        if (_ctx.IsNoReturn(t))
        {
            call.NoReturn = true;
            Terminate(new Unreachable { Addr = pc, Reason = "call does not return" });
            return true;
        }
        return false;
    }

    private bool LiftBr(ulong pc, uint word)
    {
        int rn = A64.Rn(word);

        Terminate(new IndirectJump(ReadInt(rn, true)) { Addr = pc });
        return true;
    }

    private bool LiftBCond(ulong pc, uint word, Queue<Block> work)
    {
        ulong t = A64.BranchTarget(pc, word)!.Value;
        var cc = (Cc)(word & 0xF);
        var ifTrue = BlockAt(t);
        var next = BlockAt(pc + 4);
        Expr cond = cc == Cc.Al || cc == Cc.Nv ? new BoolConst(true) : new CcOf(cc, new VarRef(Flags));
        if (ifTrue is null)
        {
            var tailBlock = new Block(t) { Index = _fn.Blocks.Count };
            var save = _cur;
            _cur = tailBlock;
            _fn.Blocks.Add(tailBlock);
            var call = NewCall(new DirectTarget(t), pc);
            call.IsTailCall = true;
            call.NoReturn = _ctx.IsNoReturn(t);
            Emit(call, pc);
            Terminate(call.NoReturn ? new Unreachable { Addr = pc } : MakeReturn(pc));
            _cur = save;
            ifTrue = tailBlock;
        }
        if (next is null)
        {
            Terminate(new Unreachable { Addr = pc, Reason = "conditional branch at the end of the function" });
            return true;
        }
        Terminate(new CondJump(cond, ifTrue, next) { Addr = pc });
        Flow(_cur, ifTrue, work);
        Flow(_cur, next, work);
        return true;
    }

    private bool LiftCbz(ulong pc, uint word, Queue<Block> work)
    {
        bool wide = (word >> 31) != 0, nz = ((word >> 24) & 1) != 0;
        int rt = (int)(word & 0x1F);
        ulong t = A64.BranchTarget(pc, word)!.Value;
        var ifTrue = BlockAt(t);
        var next = BlockAt(pc + 4);
        if (ifTrue is null || next is null)
        {
            Terminate(new Unreachable { Addr = pc, Reason = "compare-and-branch leaves the function" });
            return true;
        }
        Expr v = ReadInt(rt, wide);
        var cond = new Cmp(nz ? Cc.Ne : Cc.Eq, v, Zero(wide ? 64 : 32), wide ? 64 : 32);
        Terminate(new CondJump(cond, ifTrue, next) { Addr = pc });
        Flow(_cur, ifTrue, work);
        Flow(_cur, next, work);
        return true;
    }

    private bool LiftTbz(ulong pc, uint word, Queue<Block> work)
    {
        bool nz = ((word >> 24) & 1) != 0;
        int bit = (int)(((word >> 31) << 5) | ((word >> 19) & 0x1F));
        int rt = (int)(word & 0x1F);
        ulong t = A64.BranchTarget(pc, word)!.Value;
        var ifTrue = BlockAt(t);
        var next = BlockAt(pc + 4);
        if (ifTrue is null || next is null)
        {
            Terminate(new Unreachable { Addr = pc, Reason = "test-and-branch leaves the function" });
            return true;
        }

        Expr v = ReadInt(rt, true);
        var masked = new Bin(BinOp.And, v, new Const(1L << bit), 64);
        var cond = new Cmp(nz ? Cc.Ne : Cc.Eq, masked, Zero(), 64);
        Terminate(new CondJump(cond, ifTrue, next) { Addr = pc });
        Flow(_cur, ifTrue, work);
        Flow(_cur, next, work);
        return true;
    }

    private Return MakeReturn(ulong pc)
    {
        var r = new Return { Addr = pc };
        r.RegValues.Add(new VarRef(X(0)));
        r.RegValues.Add(new VarRef(X(1)));
        for (int i = 0; i < 4; i++) r.RegValues.Add(new VarRef(V(i)));
        return r;
    }

    private CallStmt NewCall(CallTarget target, ulong pc)
    {
        var call = new CallStmt(target) { Addr = pc, StackBase = _spOffset };

        for (int i = _cur.Stmts.Count - 1; i >= 0; i--)
        {
            var prev = _cur.Stmts[i];
            if (prev is CallStmt or AsmStmt) break;
            if (prev is StoreStmt { Address: StackAddr stackAddress } st && stackAddress.Offset >= _spOffset && stackAddress.Offset < _spOffset + 64) st.CallArgHint = true;
        }
        for (int i = 0; i < 8; i++) call.RegArgs.Add(new VarRef(X(i)));
        for (int i = 0; i < 8; i++) call.RegArgs.Add(new VarRef(V(i)));

        call.RegArgs.Add(new VarRef(X(8)));

        call.Outputs.Add(X(0));
        call.Outputs.Add(X(1));
        for (int i = 0; i < 4; i++) call.Outputs.Add(V(i));
        for (int i = 2; i < 18; i++) call.Outputs.Add(X(i));
        return call;
    }

    private static bool IsAddSubImm(uint word, out bool sub, out int rd, out int rn, out long imm, out bool setFlags)
    {
        sub = false; rd = rn = 0; imm = 0; setFlags = false;
        if ((word & 0x1F000000) != 0x11000000) return false;
        sub = ((word >> 30) & 1) != 0;
        setFlags = ((word >> 29) & 1) != 0;
        imm = (word >> 10) & 0xFFF;
        if (((word >> 22) & 1) != 0) imm <<= 12;
        rd = (int)(word & 0x1F);
        rn = (int)((word >> 5) & 0x1F);
        return true;
    }

    private static bool IsLdStPairWriteback(uint word, out long delta, out int baseReg)
    {
        delta = 0; baseReg = 0;
        if ((word & 0x3A000000) != 0x28000000) return false;
        uint type = (word >> 23) & 3;
        if (type is not (1 or 3)) return false;
        int scale = PairScale(word);
        delta = A64.SignExtend((word >> 15) & 0x7F, 7) * scale;
        baseReg = (int)((word >> 5) & 0x1F);
        return true;
    }

    private static bool IsLdStImmWriteback(uint word, out long delta, out int baseReg)
    {
        delta = 0; baseReg = 0;
        if ((word & 0x3B200000) != 0x38000000) return false;
        uint mode = (word >> 10) & 3;
        if (mode is not (1 or 3)) return false;
        delta = A64.SignExtend((word >> 12) & 0x1FF, 9);
        baseReg = (int)((word >> 5) & 0x1F);
        return true;
    }

    private static int PairScale(uint word)
    {
        uint opc = word >> 30;
        bool v = ((word >> 26) & 1) != 0;
        if (v) return opc switch { 0 => 4, 1 => 8, _ => 16 };
        return opc switch { 0 => 4, 2 => 8, _ => 4 };
    }

    private static ulong DecodeBitMask(uint n, uint imms, uint immr, bool wide, out bool valid)
    {
        valid = false;
        uint combined = (n << 6) | (~imms & 0x3F);
        if (combined == 0) return 0;
        int len = 31 - System.Numerics.BitOperations.LeadingZeroCount(combined);
        if (len < 1) return 0;
        if (!wide && n != 0) return 0;
        int esize = 1 << len;
        uint levels = (uint)(esize - 1);
        uint s = imms & levels, r = immr & levels;
        if (s == levels) return 0;
        valid = true;
        ulong welem = s + 1 >= 64 ? ulong.MaxValue : (1UL << (int)(s + 1)) - 1;

        ulong mask = esize >= 64 ? ulong.MaxValue : (1UL << esize) - 1;
        ulong rot = r == 0 ? welem : ((welem >> (int)r) | (welem << (int)(esize - r))) & mask;

        ulong result = 0;
        for (int i = 0; i < 64; i += esize) result |= rot << i;
        return wide ? result : result & 0xFFFFFFFF;
    }

    private bool LiftDpImm(ulong pc, uint word)
    {
        bool sf = (word >> 31) != 0;
        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F);
        int width = sf ? 64 : 32;

        if (((word >> 24) & 0x1F) == 0b10000)
        {
            bool page = (word >> 31) != 0;
            ulong target = page ? A64.AdrpTarget(pc, word) : A64.AdrTarget(pc, word);
            WriteInt(pc, rd, true, new Const((long)target));
            return true;
        }

        switch ((word >> 23) & 0x3F)
        {
            case 0b100010:
                {
                    IsAddSubImm(word, out bool sub, out _, out _, out long imm, out bool flags);
                    var left = ReadIntSp(rn, sf);
                    Expr right = new Const(imm, width);
                    if (flags)
                    {
                        Expr f = sub ? new FlagsSub(left, right, width) : new FlagsAdd(left, right, width);
                        if (rd != 31) WriteInt(pc, rd, sf, new Bin(sub ? BinOp.Sub : BinOp.Add, left, right, width));
                        Emit(new Assign(Flags, f), pc);
                        return true;
                    }
                    Expr value = AddConst(left, sub ? -imm : imm, width);
                    if (rd == 31) { WriteIntSp(pc, 31, sf, value); return true; }
                    WriteInt(pc, rd, sf, value);
                    return true;
                }
            case 0b100100:
                {
                    uint opc = (word >> 29) & 3;
                    uint n = (word >> 22) & 1, immr = (word >> 16) & 0x3F, imms = (word >> 10) & 0x3F;
                    ulong mask = DecodeBitMask(n, imms, immr, sf, out bool valid);
                    if (!valid) return false;
                    var leftOperand = ReadInt(rn, sf);
                    var rightOperand = new Const((long)mask, width);
                    BinOp op = opc switch { 0 or 3 => BinOp.And, 1 => BinOp.Or, _ => BinOp.Xor };
                    if (opc == 3) Emit(new Assign(Flags, new FlagsTest(leftOperand, rightOperand, width)), pc);
                    if (opc == 3 && rd == 31) return true;
                    if (rd == 31)
                    {
                        _failure ??= $"stack pointer set to a computed value at 0x{pc:X} (dynamic stack allocation)";
                        return true;
                    }
                    WriteInt(pc, rd, sf, rn == 31 && opc == 1 ? rightOperand : new Bin(op, leftOperand, rightOperand, width));
                    return true;
                }
            case 0b100101:
                {
                    uint opc = (word >> 29) & 3;
                    int hw = (int)((word >> 21) & 3);
                    ulong imm16 = (word >> 5) & 0xFFFF;
                    if (!sf && hw > 1) return false;
                    int shift = hw * 16;
                    switch (opc)
                    {
                        case 0:
                            {
                                ulong v = ~(imm16 << shift);
                                WriteInt(pc, rd, sf, new Const(sf ? (long)v : (long)(uint)v, width));
                                return true;
                            }
                        case 2:
                            WriteInt(pc, rd, sf, new Const((long)(imm16 << shift), width));
                            return true;
                        case 3:
                            {
                                long keep = ~(0xFFFFL << shift);
                                var old = ReadInt(rd, sf);
                                var cleared = new Bin(BinOp.And, old, new Const(keep, width), width);
                                WriteInt(pc, rd, sf, new Bin(BinOp.Or, cleared, new Const((long)(imm16 << shift), width), width));
                                return true;
                            }
                    }
                    return false;
                }
            case 0b100110:
                return LiftBitfield(pc, word);
            case 0b100111:
                {
                    int rm = (int)((word >> 16) & 0x1F);
                    int lsb = (int)((word >> 10) & 0x3F);
                    if (!sf && lsb > 31) return false;
                    if (lsb == 0)
                    {
                        WriteInt(pc, rd, sf, ReadInt(rm, sf));
                        return true;
                    }
                    if (rn == rm)
                    {
                        WriteInt(pc, rd, sf, new Bin(BinOp.Ror, ReadInt(rn, sf), new Const(lsb, 32), width));
                        return true;
                    }
                    var hi = new Bin(BinOp.Shl, ReadInt(rn, sf), new Const(width - lsb, 32), width);
                    var lo = new Bin(BinOp.LShr, ReadInt(rm, sf), new Const(lsb, 32), width);
                    WriteInt(pc, rd, sf, new Bin(BinOp.Or, hi, lo, width));
                    return true;
                }
        }
        return false;
    }

    private static Expr AddConst(Expr left, long imm, int width)
    {
        if (left is StackAddr stackAddress && width == 64) return new StackAddr(stackAddress.Offset + imm);
        if (imm == 0) return left;
        return imm < 0 ? new Bin(BinOp.Sub, left, new Const(-imm, width), width) : new Bin(BinOp.Add, left, new Const(imm, width), width);
    }

    private bool LiftBitfield(ulong pc, uint word)
    {
        bool sf = (word >> 31) != 0;
        uint opc = (word >> 29) & 3;
        uint immr = (word >> 16) & 0x3F, imms = (word >> 10) & 0x3F;
        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F);
        int width = sf ? 64 : 32;
        var src = ReadInt(rn, sf);

        if (opc == 1)
        {
            var dst = ReadInt(rd, sf);
            int len, lsb, srcShift;
            if (imms >= immr) { len = (int)(imms - immr + 1); lsb = 0; srcShift = (int)immr; }
            else { len = (int)imms + 1; lsb = width - (int)immr; srcShift = 0; }
            long fieldMask = len >= 64 ? -1 : (1L << len) - 1;
            long placed = fieldMask << lsb;
            Expr shifted = srcShift == 0 ? src : new Bin(BinOp.LShr, src, new Const(srcShift, 32), width);
            Expr field = new Bin(BinOp.And, shifted, new Const(fieldMask, width), width);
            if (lsb != 0) field = new Bin(BinOp.Shl, field, new Const(lsb, 32), width);
            Expr kept = new Bin(BinOp.And, dst, new Const(~placed, width), width);
            WriteInt(pc, rd, sf, new Bin(BinOp.Or, kept, field, width));
            return true;
        }

        bool signed = opc == 0;

        if (imms == (uint)(width - 1))
        {
            var op = signed ? BinOp.AShr : BinOp.LShr;
            WriteInt(pc, rd, sf, new Bin(op, src, new Const(immr, 32), width));
            return true;
        }
        if (imms + 1 == immr)
        {
            WriteInt(pc, rd, sf, new Bin(BinOp.Shl, src, new Const(width - 1 - (int)imms, 32), width));
            return true;
        }
        if (immr == 0 && imms is 7 or 15 or 31)
        {
            int from = (int)imms + 1;
            var ext = new Ext(signed, from, src);
            if (sf) WriteInt(pc, rd, true, ext);
            else WriteInt(pc, rd, false, new Trunc(ext, 32));
            return true;
        }
        if (imms >= immr)
        {
            int len = (int)(imms - immr + 1);
            Expr shifted = immr == 0 ? src : new Bin(signed ? BinOp.AShr : BinOp.LShr, src, new Const(immr, 32), width);
            if (signed)
            {
                WriteInt(pc, rd, sf, sf ? new Ext(true, len, shifted) : new Trunc(new Ext(true, len, shifted), 32));
            }
            else
            {
                long mask = len >= 64 ? -1 : (1L << len) - 1;
                WriteInt(pc, rd, sf, new Bin(BinOp.And, shifted, new Const(mask, width), width));
            }
            return true;
        }
        {
            int len = (int)imms + 1;
            int lsb = width - (int)immr;
            long mask = len >= 64 ? -1 : (1L << len) - 1;
            Expr field = new Bin(BinOp.And, src, new Const(mask, width), width);
            if (signed) field = sf ? new Ext(true, len, src) : new Trunc(new Ext(true, len, src), 32);
            WriteInt(pc, rd, sf, new Bin(BinOp.Shl, field, new Const(lsb, 32), width));
            return true;
        }
    }

    private bool LiftDpReg(ulong pc, uint word)
    {
        bool sf = (word >> 31) != 0;
        int width = sf ? 64 : 32;
        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F), rm = (int)((word >> 16) & 0x1F);

        if ((word & 0x1F000000) == 0x0A000000)
        {
            uint opc = (word >> 29) & 3;
            bool invert = ((word >> 21) & 1) != 0;
            int shiftType = (int)((word >> 22) & 3);
            int amount = (int)((word >> 10) & 0x3F);
            if (!sf && amount > 31) return false;
            Expr right = ApplyShift(ReadInt(rm, sf), shiftType, amount, width);
            if (invert) right = new Un(UnOp.Not, right, width);
            var left = ReadInt(rn, sf);

            if (opc == 1 && rn == 31 && !invert && amount == 0 && shiftType == 0)
            {
                WriteInt(pc, rd, sf, sf ? ReadInt(rm, true) : ReadInt(rm, false));
                return true;
            }
            if (opc == 1 && rn == 31 && invert)
            {
                WriteInt(pc, rd, sf, new Un(UnOp.Not, ApplyShift(ReadInt(rm, sf), shiftType, amount, width), width));
                return true;
            }

            BinOp op = opc switch { 0 or 3 => BinOp.And, 1 => BinOp.Or, _ => BinOp.Xor };
            var logicalResult = new Bin(op, left, right, width);
            if (opc == 3)
            {
                Emit(new Assign(Flags, new FlagsTest(left, right, width)), pc);
                if (rd == 31) return true;
            }
            WriteInt(pc, rd, sf, logicalResult);
            return true;
        }

        if ((word & 0x1F200000) == 0x0B000000)
        {
            bool sub = ((word >> 30) & 1) != 0, setFlags = ((word >> 29) & 1) != 0;
            int shiftType = (int)((word >> 22) & 3);
            int amount = (int)((word >> 10) & 0x3F);
            if (shiftType == 3 || (!sf && amount > 31)) return false;
            var leftOperand = ReadInt(rn, sf);
            Expr rightOperand = ApplyShift(ReadInt(rm, sf), shiftType, amount, width);
            return EmitAddSub(pc, rd, sf, sub, setFlags, leftOperand, rightOperand);
        }

        if ((word & 0x1F200000) == 0x0B200000)
        {
            bool sub = ((word >> 30) & 1) != 0, setFlags = ((word >> 29) & 1) != 0;
            int option = (int)((word >> 13) & 7), imm3 = (int)((word >> 10) & 7);
            var a = ReadIntSp(rn, sf);
            Expr b = ApplyExtend(ReadInt(rm, sf), option, imm3, sf);
            if (rd == 31 && !setFlags)
            {
                if (rn == 31 && b is Const c && _spKnown) { _spOffset += sub ? -c.Value : c.Value; return true; }
                return false;
            }
            return EmitAddSub(pc, rd, sf, sub, setFlags, a, b);
        }

        if ((word & 0x1FE00000) == 0x1A000000) return false;

        if ((word & 0x3FE00410) == 0x3A400000)
        {
            bool isSub = ((word >> 30) & 1) != 0;
            bool immForm = ((word >> 11) & 1) != 0;
            var cc = (Cc)((word >> 12) & 0xF);
            int nzcv = (int)(word & 0xF);
            var a = ReadInt(rn, sf);
            Expr b = immForm ? new Const((word >> 16) & 0x1F, width) : ReadInt(rm, sf);
            Expr real = isSub ? new FlagsSub(a, b, width) : new FlagsAdd(a, b, width);
            var cond = new CcOf(cc, new VarRef(Flags));
            Emit(new Assign(Flags, new FlagsSelect(cond, real, new FlagsConst(nzcv))), pc);
            return true;
        }

        if ((word & 0x3FE00800) == 0x1A800000)
        {
            bool op = ((word >> 30) & 1) != 0;
            int o2 = (int)((word >> 10) & 1);
            var cc = (Cc)((word >> 12) & 0xF);
            var cond = new CcOf(cc, new VarRef(Flags));
            Expr a = ReadInt(rn, sf), b = ReadInt(rm, sf);
            Expr falseVal = (op, o2) switch
            {
                (false, 0) => b,
                (false, 1) => new Bin(BinOp.Add, b, new Const(1, width), width),
                (true, 0) => new Un(UnOp.Not, b, width),
                _ => new Un(UnOp.Neg, b, width),
            };

            if (rn == 31 && rm == 31 && !op && o2 == 1)
            {
                WriteInt(pc, rd, sf, new Select(new CcOf(Invert(cc), new VarRef(Flags)), new Const(1, width), new Const(0, width)));
                return true;
            }
            if (rn == 31 && rm == 31 && op && o2 == 0)
            {
                WriteInt(pc, rd, sf, new Select(new CcOf(Invert(cc), new VarRef(Flags)), new Const(-1, width), new Const(0, width)));
                return true;
            }
            WriteInt(pc, rd, sf, new Select(cond, a, falseVal));
            return true;
        }

        if ((word & 0x5FE00000) == 0x1AC00000)
        {
            uint opcode = (word >> 10) & 0x3F;
            Expr a = ReadInt(rn, sf), b = ReadInt(rm, sf);
            switch (opcode)
            {
                case 0b000010: WriteInt(pc, rd, sf, new Bin(BinOp.UDiv, a, b, width)); return true;
                case 0b000011: WriteInt(pc, rd, sf, new Bin(BinOp.SDiv, a, b, width)); return true;
                case 0b001000: WriteInt(pc, rd, sf, new Bin(BinOp.Shl, a, b, width)); return true;
                case 0b001001: WriteInt(pc, rd, sf, new Bin(BinOp.LShr, a, b, width)); return true;
                case 0b001010: WriteInt(pc, rd, sf, new Bin(BinOp.AShr, a, b, width)); return true;
                case 0b001011: WriteInt(pc, rd, sf, new Bin(BinOp.Ror, a, b, width)); return true;
            }
            return false;
        }

        if ((word & 0x5FE00000) == 0x5AC00000)
        {
            if (((word >> 16) & 0x1F) != 0) return false;
            uint opcode = (word >> 10) & 0x3F;
            Expr a = ReadInt(rn, sf);
            switch (opcode)
            {
                case 0b000000: WriteInt(pc, rd, sf, new Un(UnOp.Rbit, a, width)); return true;
                case 0b000010 when !sf: WriteInt(pc, rd, sf, new Un(UnOp.Rev, a, width)); return true;
                case 0b000011 when sf: WriteInt(pc, rd, sf, new Un(UnOp.Rev, a, width)); return true;
                case 0b000100: WriteInt(pc, rd, sf, new Un(UnOp.Clz, a, width)); return true;
                case 0b000101: WriteInt(pc, rd, sf, new Un(UnOp.Cls, a, width)); return true;
            }
            return false;
        }

        if ((word & 0x7F000000) == 0x1B000000)
        {
            uint op31 = (word >> 21) & 7, o0 = (word >> 15) & 1;
            int ra = (int)((word >> 10) & 0x1F);
            Expr a = ReadInt(rn, sf), b = ReadInt(rm, sf), c = ReadInt(ra, sf);
            switch (op31)
            {
                case 0:
                    {
                        Expr product = new Bin(BinOp.Mul, a, b, width);
                        Expr result = ra == 31 ? (o0 == 0 ? product : new Un(UnOp.Neg, product, width))
                                               : new Bin(o0 == 0 ? BinOp.Add : BinOp.Sub, c, product, width);
                        WriteInt(pc, rd, sf, result);
                        return true;
                    }
                case 1 or 5:
                    {
                        bool signed = op31 == 1;
                        Expr xa = new Ext(signed, 32, a), xb = new Ext(signed, 32, b);
                        Expr product = new Bin(BinOp.Mul, xa, xb, 64);
                        Expr acc = ReadInt(ra, true);
                        Expr result = ra == 31 ? (o0 == 0 ? product : new Un(UnOp.Neg, product)) : new Bin(o0 == 0 ? BinOp.Add : BinOp.Sub, acc, product);
                        WriteInt(pc, rd, true, result);
                        return true;
                    }
                case 2 when o0 == 0 && sf:
                    WriteInt(pc, rd, true, new Bin(BinOp.SMulH, ReadInt(rn, true), ReadInt(rm, true)));
                    return true;
                case 6 when o0 == 0 && sf:
                    WriteInt(pc, rd, true, new Bin(BinOp.UMulH, ReadInt(rn, true), ReadInt(rm, true)));
                    return true;
            }
            return false;
        }

        return false;
    }

    private static Cc Invert(Cc cc) => (Cc)((int)cc ^ 1);

    private bool EmitAddSub(ulong pc, int rd, bool sf, bool sub, bool setFlags, Expr left, Expr right)
    {
        int width = sf ? 64 : 32;
        var result = new Bin(sub ? BinOp.Sub : BinOp.Add, left, right, width);
        if (setFlags)
        {
            if (rd != 31) WriteInt(pc, rd, sf, result);
            Emit(new Assign(Flags, sub ? new FlagsSub(left, right, width) : new FlagsAdd(left, right, width)), pc);
            return true;
        }
        if (rd == 31) return false;

        WriteInt(pc, rd, sf, result);
        return true;
    }

    private Expr ApplyShift(Expr value, int type, int amount, int width)
    {
        if (amount == 0 && type != 3) return value;
        var shiftAmount = new Const(amount, 32);
        return type switch
        {
            0 => new Bin(BinOp.Shl, value, shiftAmount, width),
            1 => new Bin(BinOp.LShr, value, shiftAmount, width),
            2 => new Bin(BinOp.AShr, value, shiftAmount, width),
            _ => new Bin(BinOp.Ror, value, shiftAmount, width),
        };
    }

    private Expr ApplyExtend(Expr value, int option, int shift, bool wide)
    {
        Expr ext = option switch
        {
            0 => new Ext(false, 8, value),
            1 => new Ext(false, 16, value),
            2 => wide ? new Ext(false, 32, value) : value,
            4 => new Ext(true, 8, value),
            5 => new Ext(true, 16, value),
            6 => new Ext(true, 32, value),
            _ => value,
        };
        if (shift != 0) ext = new Bin(BinOp.Shl, ext, new Const(shift, 32), wide ? 64 : 32);
        return ext;
    }

    private Expr Address(int baseReg, long offset)
    {
        if (baseReg == 31 && _spKnown) return new StackAddr(_spOffset + offset);
        if (baseReg == 29 && _fpOffset is { } fp) return new StackAddr(fp + offset);
        Expr b = ReadIntSp(baseReg, true);
        return offset == 0 ? b : new Bin(BinOp.Add, b, new Const(offset), 64);
    }

    private void MoveBase(ulong pc, int baseReg, long delta)
    {
        if (baseReg == 31) { if (_spKnown) _spOffset += delta; return; }
        if (baseReg == 29 && _fpOffset is not null) return;
        Emit(new Assign(X(baseReg), new Bin(BinOp.Add, new VarRef(X(baseReg)), new Const(delta), 64)), pc);
    }

    private bool LiftLoadStore(ulong pc, uint word)
    {
        if ((word & 0x3B000000) == 0x18000000)
        {
            uint opc = word >> 30;
            bool v = ((word >> 26) & 1) != 0;
            int rt = (int)(word & 0x1F);
            ulong target = A64.LdrLiteralTarget(pc, word);
            if (v)
            {
                int fbytes = opc switch { 0 => 4, 1 => 8, _ => 16 };
                EmitFloatLoad(pc, rt, new Const((long)target), fbytes);
                return true;
            }
            if (opc == 3) return true;
            var load = new Load(new Const((long)target), opc == 1 ? 8 : 4, opc == 2);
            WriteInt(pc, rt, opc != 0, load);
            return true;
        }

        if ((word & 0x3A000000) == 0x28000000)
        {
            uint opc = word >> 30;
            bool v = ((word >> 26) & 1) != 0;
            bool isLoad = ((word >> 22) & 1) != 0;
            uint type = (word >> 23) & 3;
            if (type == 0) return false;
            int rt = (int)(word & 0x1F), rt2 = (int)((word >> 10) & 0x1F), rn = (int)((word >> 5) & 0x1F);
            int scale = PairScale(word);
            long off = A64.SignExtend((word >> 15) & 0x7F, 7) * scale;
            bool pre = type == 3, post = type == 1;
            if (isLoad && !v && rt == rt2) return false;

            Expr? snapshot = null;
            if (isLoad && !v && rn != 31 && (rn == rt || rn == rt2) && !(rn == 29 && _fpOffset is not null))
            {
                var temporary = NewTemp();
                Emit(new Assign(temporary, new VarRef(X(rn))), pc);
                snapshot = new VarRef(temporary);
            }

            if (pre) MoveBase(pc, rn, off);
            long accessOff = pre || post ? 0 : off;
            Expr a1 = snapshot is null ? Address(rn, accessOff) : (accessOff == 0 ? snapshot : new Bin(BinOp.Add, snapshot, new Const(accessOff), 64));
            Expr a2 = snapshot is null ? Address(rn, accessOff + scale) : new Bin(BinOp.Add, snapshot, new Const(accessOff + scale), 64);

            if (v)
            {
                if (isLoad)
                {
                    EmitFloatLoad(pc, rt, a1, scale);
                    EmitFloatLoad(pc, rt2, a2, scale);
                }
                else
                {
                    Emit(new StoreStmt(a1, ReadFloatReg(rt, scale), scale, true), pc);
                    Emit(new StoreStmt(a2, ReadFloatReg(rt2, scale), scale, true), pc);
                }
            }
            else if (isLoad)
            {
                bool ldpsw = opc == 1;
                bool wide = opc == 2 || ldpsw;
                WriteInt(pc, rt, wide, new Load(a1, scale, ldpsw));
                WriteInt(pc, rt2, wide, new Load(a2, scale, ldpsw));
            }
            else
            {
                Emit(new StoreStmt(a1, ReadInt(rt, opc == 2), scale), pc);
                Emit(new StoreStmt(a2, ReadInt(rt2, opc == 2), scale), pc);
            }
            if (post) MoveBase(pc, rn, off);
            return true;
        }

        if (LiftAtomic(pc, word)) return true;

        if ((word & 0x3B000000) == 0x39000000 || (word & 0x3B000000) == 0x38000000)
        {
            uint size = word >> 30;
            bool v = ((word >> 26) & 1) != 0;
            uint opc = (word >> 22) & 3;
            int rt = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F);
            bool unsignedImm = (word & 0x3B000000) == 0x39000000;

            if (!v && size == 3 && opc == 2) return true;
            int bytes = v && size == 0 && (opc & 2) != 0 ? 16 : 1 << (int)size;
            bool isLoad = v ? (opc & 1) != 0 : opc != 0;

            Expr addr;
            long indexDelta = 0;
            bool pre = false, post = false;
            if (unsignedImm)
            {
                long imm = (word >> 10) & 0xFFF;
                addr = Address(rn, imm * bytes);
            }
            else
            {
                uint mode = (word >> 10) & 3;
                bool regForm = ((word >> 21) & 1) != 0;
                if (regForm)
                {
                    if (mode != 2) return false;
                    int rm = (int)((word >> 16) & 0x1F);
                    int option = (int)((word >> 13) & 7);
                    bool scaled = ((word >> 12) & 1) != 0;
                    int amount = scaled ? System.Numerics.BitOperations.Log2((uint)bytes) : 0;
                    Expr index = ApplyExtend(ReadInt(rm, true), option, amount, true);
                    addr = new Bin(BinOp.Add, Address(rn, 0), index, 64);
                }
                else
                {
                    long imm = A64.SignExtend((word >> 12) & 0x1FF, 9);
                    if (mode == 0) addr = Address(rn, imm);
                    else if (mode == 1) { post = true; indexDelta = imm; addr = Address(rn, 0); }
                    else if (mode == 3) { pre = true; indexDelta = imm; addr = null!; }
                    else return false;
                }
            }

            Expr? snapshot = null;
            if (isLoad && !v && rn == rt && rn != 31 && !(rn == 29 && _fpOffset is not null) && (pre || post))
                return false;
            if (pre)
            {
                MoveBase(pc, rn, indexDelta);
                addr = Address(rn, 0);
            }
            _ = snapshot;

            if (v)
            {
                if (isLoad) EmitFloatLoad(pc, rt, addr, bytes);
                else Emit(new StoreStmt(addr, ReadFloatReg(rt, bytes), bytes, true), pc);
            }
            else if (isLoad)
            {
                bool signedLoad = opc >= 2;
                bool dest64 = opc == 2 || size == 3;
                var ld = new Load(addr, bytes, signedLoad);
                WriteInt(pc, rt, dest64, signedLoad && !dest64 ? new Trunc(ld, 32) : ld);
            }
            else
            {
                Emit(new StoreStmt(addr, ReadInt(rt, size == 3), bytes), pc);
            }
            if (post) MoveBase(pc, rn, indexDelta);
            return true;
        }

        if ((word & 0x3F000000) == 0x08000000)
        {
            uint size = word >> 30;
            bool l = ((word >> 22) & 1) != 0;
            bool o2 = ((word >> 23) & 1) != 0, o1 = ((word >> 21) & 1) != 0;
            int rt = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F);
            int bytes = 1 << (int)size;

            if (o2 && !o1 && ((word >> 10) & 0x1F) == 0x1F && ((word >> 16) & 0x1F) == 0x1F)
            {
                if (l) WriteInt(pc, rt, size == 3, new Load(Address(rn, 0), bytes));
                else Emit(new StoreStmt(Address(rn, 0), ReadInt(rt, size == 3), bytes), pc);
                return true;
            }
        }
        return false;
    }

    private bool LiftAtomic(ulong pc, uint word)
    {
        if ((word & 0x3FA07C00) == 0x08007C00) return LiftExclusive(pc, word);
        if ((word & 0x3F200C00) == 0x38200000) return LiftAtomicUpdate(pc, word);
        if ((word & 0x3FA0FC00) == 0x08A07C00) return LiftCompareAndSwap(pc, word);
        return false;
    }

    private bool LiftExclusive(ulong pc, uint word)
    {
        uint size = word >> 30;
        bool wide = size == 3;
        int rs = (int)((word >> 16) & 0x1F), rt = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F);
        if (((word >> 22) & 1) != 0)
        {
            WriteInt(pc, rt, wide, new Load(Address(rn, 0), 1 << (int)size));
            return true;
        }
        Emit(new StoreStmt(Address(rn, 0), ReadInt(rt, wide), 1 << (int)size), pc);
        WriteInt(pc, rs, false, Zero(32));
        return true;
    }

    private bool LiftAtomicUpdate(ulong pc, uint word)
    {
        uint opc = (word >> 12) & 7;
        bool swap = ((word >> 15) & 1) != 0;
        if (swap ? opc != 0 : opc > 3) return false;
        uint size = word >> 30;
        int bytes = 1 << (int)size, bits = bytes * 8;
        int rs = (int)((word >> 16) & 0x1F), rt = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F);
        var old = NewTemp();
        old.Bits = bits;
        Emit(new Assign(old, new Load(Address(rn, 0), bytes)), pc);
        var current = new VarRef(old);
        var operand = Low(ReadInt(rs, size == 3), bits);
        Expr updated = swap ? operand : opc switch
        {
            0 => new Bin(BinOp.Add, current, operand, bits),
            1 => new Bin(BinOp.And, current, new Un(UnOp.Not, operand, bits), bits),
            2 => new Bin(BinOp.Xor, current, operand, bits),
            _ => new Bin(BinOp.Or, current, operand, bits),
        };
        Emit(new StoreStmt(Address(rn, 0), updated, bytes), pc);
        WriteInt(pc, rt, size == 3, new VarRef(old));
        return true;
    }

    private bool LiftCompareAndSwap(ulong pc, uint word)
    {
        uint size = word >> 30;
        int bytes = 1 << (int)size, bits = bytes * 8;
        int rs = (int)((word >> 16) & 0x1F), rt = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F);
        var old = NewTemp();
        old.Bits = bits;
        Emit(new Assign(old, new Load(Address(rn, 0), bytes)), pc);
        var current = new VarRef(old);
        var expected = Low(ReadInt(rs, size == 3), bits);
        var replacement = Low(ReadInt(rt, size == 3), bits);
        var selected = new Select(new Cmp(Cc.Eq, current, expected, bits), replacement, current);
        Emit(new StoreStmt(Address(rn, 0), selected, bytes), pc);
        WriteInt(pc, rs, size == 3, current);
        return true;
    }

    private static Expr Low(Expr value, int bits) => value.Bits == bits ? value : new Trunc(value, bits);

    private static Expr LaneConstant(uint bits)
    {
        uint exponent = (bits >> 23) & 0xFF;
        if (exponent is 0 or 0xFF) return new Const((int)bits, 32);
        return new FConst(BitConverter.Int32BitsToSingle((int)bits), false);
    }

    private Expr ReadFloatReg(int register, int bytes) => bytes switch
    {
        4 => new Trunc(new VarRef(V(register)), 32),
        8 => new Trunc(new VarRef(V(register)), 64),
        1 or 2 => new Trunc(new VarRef(V(register)), bytes * 8),
        _ => new VarRef(V(register)),
    };

    private void EmitFloatLoad(ulong pc, int rt, Expr addr, int bytes)
    {
        Emit(new Assign(V(rt), new Load(addr, bytes, false, true)), pc);
    }

    private bool LiftFp(ulong pc, uint word)
    {
        if ((word & 0x5E000000) != 0x1E000000) return false;
        uint ftype = (word >> 22) & 3;
        if (ftype is not (0 or 1)) return false;
        bool dbl = ftype == 1;
        int bits = dbl ? 64 : 32;
        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F), rm = (int)((word >> 16) & 0x1F);
        var left = FloatVar(rn, dbl);
        var right = FloatVar(rm, dbl);

        if ((word & 0x7F20FC00) == 0x1E200000)
        {
            bool sf = (word >> 31) != 0;
            uint rmode = (word >> 19) & 3, opcode = (word >> 16) & 7;
            if (rmode == 0 && opcode == 2)
            {
                Emit(new Assign(V(rd), new Cvt(CvtKind.SIntToFloat, ReadInt(rn, sf), bits, sf ? 64 : 32)), pc);
                return true;
            }
            if (rmode == 0 && opcode == 3)
            {
                Emit(new Assign(V(rd), new Cvt(CvtKind.UIntToFloat, ReadInt(rn, sf), bits, sf ? 64 : 32)), pc);
                return true;
            }
            if ((rmode == 3 && opcode == 0) || (rmode == 0 && opcode == 0) || (rmode == 1 && opcode == 0) || (rmode == 2 && opcode == 0))
            {
                var kind = CvtKind.FloatToSInt;
                Expr src = rmode switch
                {
                    3 => left,
                    1 => new FUn(FOp.Ceil, left, dbl),
                    2 => new FUn(FOp.Floor, left, dbl),
                    _ => new FUn(FOp.Round, left, dbl),
                };
                WriteInt(pc, rd, sf, new Cvt(kind, src, sf ? 64 : 32, bits));
                return true;
            }
            if ((rmode == 3 && opcode == 1) || (rmode == 0 && opcode == 1) || (rmode == 1 && opcode == 1) || (rmode == 2 && opcode == 1))
            {
                Expr src = rmode switch
                {
                    3 => left,
                    1 => new FUn(FOp.Ceil, left, dbl),
                    2 => new FUn(FOp.Floor, left, dbl),
                    _ => new FUn(FOp.Round, left, dbl),
                };
                WriteInt(pc, rd, sf, new Cvt(CvtKind.FloatToUInt, src, sf ? 64 : 32, bits));
                return true;
            }
            if (rmode == 0 && opcode == 6)
            {
                WriteInt(pc, rd, sf, new Cvt(CvtKind.FloatToBits, left, sf ? 64 : 32, bits));
                return true;
            }
            if (rmode == 0 && opcode == 7)
            {
                Emit(new Assign(V(rd), new Cvt(CvtKind.BitsToFloat, ReadInt(rn, sf), bits, sf ? 64 : 32)), pc);
                return true;
            }
            return false;
        }

        if ((word & 0x7F3E0000) == 0x1E180000 || (word & 0x7F3E0000) == 0x1E020000)
        {
            bool sf = (word >> 31) != 0, unsigned = ((word >> 16) & 1) != 0, toInt = ((word >> 19) & 1) != 0;
            int fbits = 64 - (int)((word >> 10) & 0x3F);
            if (!sf && fbits > 32) return false;
            var scale = new FConst(Math.Pow(2, fbits), dbl);
            if (toInt)
            {
                WriteInt(pc, rd, sf, new Cvt(unsigned ? CvtKind.FloatToUInt : CvtKind.FloatToSInt, new FBin(FOp.Mul, left, scale, dbl), sf ? 64 : 32, bits));
                return true;
            }
            Emit(new Assign(V(rd), new FBin(FOp.Div, new Cvt(unsigned ? CvtKind.UIntToFloat : CvtKind.SIntToFloat, ReadInt(rn, sf), bits, sf ? 64 : 32), scale, dbl)), pc);
            return true;
        }

        if ((word & 0xFF207C00) == 0x1E204000 || (word & 0xFF207C00) == 0x1E204000)
        {
            uint opcode = (word >> 15) & 0x3F;
            switch (opcode)
            {
                case 0: Emit(new Assign(V(rd), left), pc); return true;
                case 1: Emit(new Assign(V(rd), new FUn(FOp.Abs, left, dbl)), pc); return true;
                case 2: Emit(new Assign(V(rd), new FUn(FOp.Neg, left, dbl)), pc); return true;
                case 3: Emit(new Assign(V(rd), new FUn(FOp.Sqrt, left, dbl)), pc); return true;
                case 4 when dbl: Emit(new Assign(V(rd), new Cvt(CvtKind.FloatToFloat, left, 32, 64)), pc); return true;
                case 5 when !dbl: Emit(new Assign(V(rd), new Cvt(CvtKind.FloatToFloat, left, 64, 32)), pc); return true;
                case 8: Emit(new Assign(V(rd), new FUn(FOp.Round, left, dbl)), pc); return true;
                case 9: Emit(new Assign(V(rd), new FUn(FOp.Ceil, left, dbl)), pc); return true;
                case 10: Emit(new Assign(V(rd), new FUn(FOp.Floor, left, dbl)), pc); return true;
                case 11: Emit(new Assign(V(rd), new FUn(FOp.Trunc, left, dbl)), pc); return true;
                case 12: Emit(new Assign(V(rd), new FUn(FOp.Round, left, dbl)), pc); return true;
                case 14 or 15: Emit(new Assign(V(rd), new FUn(FOp.Round, left, dbl)), pc); return true;
            }
            return false;
        }

        if ((word & 0xFF20FC07) == 0x1E202000 || (word & 0xFF20FC07) == 0x1E202010)
        {
            bool zero = ((word >> 3) & 1) != 0;
            Expr other = zero ? new FConst(0, dbl) : right;
            Emit(new Assign(Flags, new FlagsFloat(left, other, dbl)), pc);
            return true;
        }

        if ((word & 0xFF200C00) == 0x1E200400)
        {
            var cc = (Cc)((word >> 12) & 0xF);
            int nzcv = (int)(word & 0xF);
            var cond = new CcOf(cc, new VarRef(Flags));
            Emit(new Assign(Flags, new FlagsSelect(cond, new FlagsFloat(left, right, dbl), new FlagsConst(nzcv))), pc);
            return true;
        }

        if ((word & 0xFF200C00) == 0x1E200800)
        {
            uint opcode = (word >> 12) & 0xF;
            Expr? res = opcode switch
            {
                0 => new FBin(FOp.Mul, left, right, dbl),
                1 => new FBin(FOp.Div, left, right, dbl),
                2 => new FBin(FOp.Add, left, right, dbl),
                3 => new FBin(FOp.Sub, left, right, dbl),
                4 or 6 => new FBin(FOp.Max, left, right, dbl),
                5 or 7 => new FBin(FOp.Min, left, right, dbl),
                8 => new FUn(FOp.Neg, new FBin(FOp.Mul, left, right, dbl), dbl),
                _ => null,
            };
            if (res is null) return false;
            Emit(new Assign(V(rd), res), pc);
            return true;
        }

        if ((word & 0xFF200C00) == 0x1E200C00)
        {
            var cc = (Cc)((word >> 12) & 0xF);
            Emit(new Assign(V(rd), new Select(new CcOf(cc, new VarRef(Flags)), left, right)), pc);
            return true;
        }

        if ((word & 0xFF201FE0) == 0x1E201000)
        {
            int imm8 = (int)((word >> 13) & 0xFF);
            Emit(new Assign(V(rd), new FConst(ExpandFpImm(imm8), dbl)), pc);
            return true;
        }

        if ((word & 0xFF000000) == 0x1F000000)
        {
            bool o1 = ((word >> 21) & 1) != 0, o0 = ((word >> 15) & 1) != 0;
            int ra = (int)((word >> 10) & 0x1F);
            var addend = FloatVar(ra, dbl);
            var product = new FBin(FOp.Mul, left, right, dbl);

            Expr res = (o1, o0) switch
            {
                (false, false) => new FBin(FOp.Add, addend, product, dbl),
                (false, true) => new FBin(FOp.Sub, addend, product, dbl),
                (true, false) => new FUn(FOp.Neg, new FBin(FOp.Add, addend, product, dbl), dbl),
                _ => new FBin(FOp.Sub, product, addend, dbl),
            };
            Emit(new Assign(V(rd), res), pc);
            return true;
        }
        return false;
    }

    private Expr FloatVar(int register, bool dbl) => dbl ? new Trunc(new VarRef(V(register)), 64) : new Trunc(new VarRef(V(register)), 32);

    private static double ExpandFpImm(int imm8)
    {
        int sign = (imm8 >> 7) & 1;
        int exp = (imm8 >> 4) & 7;
        int frac = imm8 & 0xF;
        int unbiased = exp switch { 0 => 1, 1 => 2, 2 => 3, 3 => 4, 4 => -3, 5 => -2, 6 => -1, _ => 0 };
        double value = (1.0 + frac / 16.0) * Math.Pow(2, unbiased);
        return sign == 1 ? -value : value;
    }

    private bool LiftSimd(ulong pc, uint word)
    {
        if ((word & 0xBF000000) == 0x0C000000) return LiftStructure(pc, word);
        if ((word & 0xBF000000) == 0x0D000000) return LiftSingleStructure(pc, word);
        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F), rm = (int)((word >> 16) & 0x1F);
        bool q = ((word >> 30) & 1) != 0;
        int lanes = q ? 4 : 2;
        Expr L(int reg, int i) => new Lane(new VarRef(V(reg)), i);
        void Set(Expr e) => Emit(new Assign(V(rd), e), pc);
        Expr Zero() => new FConst(0, false);
        List<Expr> Map(Func<int, Expr> f) { var l = new List<Expr>(); for (int i = 0; i < 4; i++) l.Add(i < lanes ? f(i) : Zero()); return l; }

        if ((word & 0x9F000000) == 0x0E000000)
        {
            if ((word & 0xBF208C00) == 0x0E000800) return LiftPermute(pc, word);
            if ((word & 0xBFE08400) == 0x2E000000) return LiftExt(pc, word);
            if ((word & 0x9FE08400) == 0x0E000400)
            {
                uint imm5 = (word >> 16) & 0x1F, imm4 = (word >> 11) & 0xF;
                bool op = ((word >> 29) & 1) != 0;
                if ((imm5 & 7) != 4) return false;
                int idx = (int)(imm5 >> 3);
                if (!op && imm4 == 0) { Set(new Pack(Map(_ => L(rn, idx)))); return true; }
                if (!op && imm4 == 1) { var v = new Cvt(CvtKind.BitsToFloat, ReadInt(rn, false), 32, 32); Set(new Pack(Map(_ => v))); return true; }
                if (!op && imm4 == 3 && q) { var v = new Cvt(CvtKind.BitsToFloat, ReadInt(rn, false), 32, 32); var l = Map(i => L(rd, i)); l[idx] = v; Set(new Pack(l)); return true; }
                if (op && q)
                {
                    int src = (int)(imm4 >> 2);
                    var l = Map(i => L(rd, i));
                    l[idx] = L(rn, src);
                    Set(new Pack(l));
                    return true;
                }
                if (!op && imm4 == 7 && !q) { WriteInt(pc, rd, false, new Cvt(CvtKind.FloatToBits, L(rn, idx), 32, 32)); return true; }
                return false;
            }

            if ((word & 0x9F200400) == 0x0E200400)
            {
                bool u = ((word >> 29) & 1) != 0;
                uint size = (word >> 22) & 3, opcode = (word >> 11) & 0x1F;
                if (opcode == 0b00011 && !u && size == 2 && rn == rm)
                {
                    Set(q ? new VarRef(V(rn)) : new Trunc(new VarRef(V(rn)), 64));
                    return true;
                }
                if (opcode == 0b00011) return LiftVectorLogic(pc, word);
                if (opcode is 0b11100 or 0b11101 && (size & 1) == 0) return LiftCompare(pc, word);
                if (size == 2 && opcode < 0b11000) return LiftIntegerLanes(pc, word);
                if (opcode < 0b11000 || (size & 1) != 0) return false;
                bool hi = (size & 2) != 0;
                Func<int, Expr>? lane = null;
                if (!u && !hi && opcode == 0b11010) lane = i => new FBin(FOp.Add, L(rn, i), L(rm, i), false);
                else if (!u && hi && opcode == 0b11010) lane = i => new FBin(FOp.Sub, L(rn, i), L(rm, i), false);
                else if (u && !hi && opcode == 0b11011) lane = i => new FBin(FOp.Mul, L(rn, i), L(rm, i), false);
                else if (u && !hi && opcode == 0b11111) lane = i => new FBin(FOp.Div, L(rn, i), L(rm, i), false);
                else if (!u && !hi && opcode == 0b11110) lane = i => new FBin(FOp.Max, L(rn, i), L(rm, i), false);
                else if (!u && hi && opcode == 0b11110) lane = i => new FBin(FOp.Min, L(rn, i), L(rm, i), false);
                else if (u && hi && opcode == 0b11010) lane = i => new FUn(FOp.Abs, new FBin(FOp.Sub, L(rn, i), L(rm, i), false), false);
                else if (!u && !hi && opcode == 0b11001) lane = i => new FBin(FOp.Add, L(rd, i), new FBin(FOp.Mul, L(rn, i), L(rm, i), false), false);
                else if (!u && hi && opcode == 0b11001) lane = i => new FBin(FOp.Sub, L(rd, i), new FBin(FOp.Mul, L(rn, i), L(rm, i), false), false);
                if (lane is not null) { Set(new Pack(Map(lane))); return true; }
                if (u && !hi && opcode == 0b11010)
                {
                    var l = new List<Expr>();
                    for (int i = 0; i < lanes; i += 2) l.Add(new FBin(FOp.Add, L(rn, i), L(rn, i + 1), false));
                    for (int i = 0; i < lanes; i += 2) l.Add(new FBin(FOp.Add, L(rm, i), L(rm, i + 1), false));
                    while (l.Count < 4) l.Add(Zero());
                    Set(new Pack(l));
                    return true;
                }
                return false;
            }

            if ((word & 0x9F3E0C00) == 0x0E200800)
            {
                bool u = ((word >> 29) & 1) != 0;
                uint size = (word >> 22) & 3, opcode = (word >> 12) & 0x1F;
                if (LiftVectorFpConvert(pc, word)) return true;
                if ((size & 1) != 0 || (size & 2) == 0) return false;
                Func<int, Expr>? lane = (u, opcode) switch
                {
                    (false, 0b00000) => i => L(rn, i ^ 1),
                    (false, 0b01111) => i => new FUn(FOp.Abs, L(rn, i), false),
                    (true, 0b01111) => i => new FUn(FOp.Neg, L(rn, i), false),
                    (true, 0b11111) => i => new FUn(FOp.Sqrt, L(rn, i), false),
                    _ => null,
                };
                if (lane is null) return false;
                Set(new Pack(Map(lane)));
                return true;
            }
            return false;
        }

        if ((word & 0x9FF80400) == 0x0F000400)
        {
            uint cmode = (word >> 12) & 0xF;
            bool op = ((word >> 29) & 1) != 0;
            int imm8 = (int)((((word >> 16) & 7) << 5) | ((word >> 5) & 0x1F));
            if (imm8 == 0 && ((!op && cmode is 0 or 2 or 4 or 6 or 8 or 10 or 12 or 14) || (op && cmode == 14))) { Set(new Pack(Map(_ => Zero()))); return true; }
            if (cmode is 0 or 2 or 4 or 6)
            {
                uint bits = (uint)imm8 << (8 * (int)(cmode >> 1));
                if (op) bits = ~bits;
                var f32 = LaneConstant(bits);
                Set(new Pack(Map(_ => f32)));
                return true;
            }
            if (cmode == 14 && op)
            {
                ulong v = 0;
                for (int bit = 0; bit < 8; bit++) if (((imm8 >> bit) & 1) != 0) v |= 0xFFUL << (8 * bit);
                Set(new Pack(Map(i => LaneConstant(i % 2 == 0 ? (uint)v : (uint)(v >> 32)))));
                return true;
            }
            if (cmode == 15 && !op && ((word >> 11) & 1) == 0) { var f = new FConst(ExpandFpImm(imm8), false); Set(new Pack(Map(_ => f))); return true; }
            return false;
        }

        if ((word & 0xDF000400) == 0x5F000000)
        {
            uint size = (word >> 22) & 3, opcode = (word >> 12) & 0xF;
            bool u = ((word >> 29) & 1) != 0;
            if (size < 2 || u) return false;
            bool dbl = size == 3;
            if (dbl && ((word >> 21) & 1) != 0) return false;
            int idx = (int)((((word >> 11) & 1) << 1) | ((word >> 21) & 1));
            if (dbl && idx != 0) return false;
            int vm = (int)(((word >> 20) & 1) << 4 | (word >> 16) & 0xF);
            int width = dbl ? 64 : 32;
            Expr a = new Trunc(new VarRef(V(rn)), width), e = dbl ? new Trunc(new VarRef(V(vm)), 64) : L(vm, idx), acc = new Trunc(new VarRef(V(rd)), width);
            Expr? res = opcode switch
            {
                0b1001 => new FBin(FOp.Mul, a, e, dbl),
                0b0001 => new FBin(FOp.Add, acc, new FBin(FOp.Mul, a, e, dbl), dbl),
                0b0101 => new FBin(FOp.Sub, acc, new FBin(FOp.Mul, a, e, dbl), dbl),
                _ => null,
            };
            if (res is null) return false;
            Set(res);
            return true;
        }

        if ((word & 0x9F000400) == 0x0F000000)
        {
            bool u = ((word >> 29) & 1) != 0;
            uint size = (word >> 22) & 3, opcode = (word >> 12) & 0xF;
            if (size != 2) return false;
            int idx = (int)((((word >> 11) & 1) << 1) | ((word >> 21) & 1));
            int vm = (int)(((word >> 20) & 1) << 4 | (word >> 16) & 0xF);
            Expr elem = L(vm, idx);
            Func<int, Expr>? lane = (u, opcode) switch
            {
                (false, 0b1001) => i => new FBin(FOp.Mul, L(rn, i), elem, false),
                (false, 0b0001) => i => new FBin(FOp.Add, L(rd, i), new FBin(FOp.Mul, L(rn, i), elem, false), false),
                (false, 0b0101) => i => new FBin(FOp.Sub, L(rd, i), new FBin(FOp.Mul, L(rn, i), elem, false), false),
                _ => null,
            };
            if (lane is null) return false;
            Set(new Pack(Map(lane)));
            return true;
        }

        if ((word & 0xDF000000) == 0x5E000000)
        {
            bool u = ((word >> 29) & 1) != 0;

            if ((word & 0xDFE0FC00) == 0x5E000400 && ((word >> 16) & 7) == 4)
            {
                Set(L(rn, (int)((word >> 19) & 3)));
                return true;
            }

            if (u && (word & 0xDFA0FC00) == 0x5EA0D400)
            {
                bool dbl = ((word >> 22) & 1) != 0;
                Expr a = dbl ? new Trunc(new VarRef(V(rn)), 64) : new Trunc(new VarRef(V(rn)), 32), b = dbl ? new Trunc(new VarRef(V(rm)), 64) : new Trunc(new VarRef(V(rm)), 32);
                Set(new FUn(FOp.Abs, new FBin(FOp.Sub, a, b, dbl), dbl));
                return true;
            }

            if (u && (word & 0xDFBFFC00) == 0x5E30D800 && ((word >> 22) & 1) == 0)
            {
                Set(new FBin(FOp.Add, L(rn, 0), L(rn, 1), false));
                return true;
            }

            if ((word & 0xDFBFFC00) == 0x5E21D800)
            {
                int bits = ((word >> 22) & 1) != 0 ? 64 : 32;
                Expr source = bits == 64 ? new Trunc(new VarRef(V(rn)), 64) : L(rn, 0);
                Set(new Cvt(u ? CvtKind.UIntToFloat : CvtKind.SIntToFloat, new Cvt(CvtKind.FloatToBits, source, bits, bits), bits, bits));
                return true;
            }
            return false;
        }

        if ((word & 0xBFFFF000) == 0x0D40C000 && ((word >> 10) & 3) == 2)
        {
            var v = new Load(Address(rn, 0), 4, false, true);
            Set(new Pack(Map(_ => v)));
            return true;
        }
        return false;
    }

    private void ResolveJumpTables()
    {
        foreach (var block in _fn.Blocks.ToList())
        {
            if (block.Term is not IndirectJump indirectJump) continue;
            if (TryResolveSwitch(block, indirectJump, out var switchJump, out var indexExpr) && switchJump is not null)
            {
                var temporary = NewTemp();
                var assign = new Assign(temporary, indexExpr!) { Addr = block.Addr, Block = block };
                block.Stmts.Insert(0, assign);
                switchJump.Value = new VarRef(temporary);
                block.Stmts[^1] = switchJump;
                switchJump.Block = block;
                switchJump.Addr = indirectJump.Addr;
                continue;
            }

            var call = NewCall(new IndirectTarget(indirectJump.Target), indirectJump.Addr);
            call.IsTailCall = true;
            call.Block = block;
            block.Stmts[^1] = call;
            var returnStatement = MakeReturn(indirectJump.Addr);
            returnStatement.Block = block;
            block.Stmts.Add(returnStatement);
        }
    }

    private bool TryResolveSwitch(Block block, IndirectJump indirectJump, out SwitchJump? result, out Expr? indexExpr)
    {
        result = null;
        indexExpr = null;

        var env = new Dictionary<int, Expr>();
        foreach (var statement in block.Stmts)
        {
            if (statement is Assign a && a.Dst.Class == RegClass.Int) env[a.Dst.Reg] = Subst(a.Value, env);
            else if (statement is CallStmt) return false;
        }
        var target = Simplify.Fold(Subst(indirectJump.Target, env));

        if (!MatchJumpTable(target, out ulong tableBase, out int entrySize, out bool signedEntries, out ulong relativeTo, out int scale, out Expr? index)) return false;

        int count = -1;
        Block? defaultBlock = null;
        foreach (var predecessor in _fn.Blocks)
        {
            if (predecessor.Term is not CondJump conditionalJump || (conditionalJump.IfFalse != block && conditionalJump.IfTrue != block)) continue;
            if (FindBound(predecessor, conditionalJump, block, index!, out int n, out var dflt)) { count = n; defaultBlock = dflt; break; }
        }
        if (count <= 0 || count > 4096 || defaultBlock is null) return false;

        var cases = new List<Block>();
        for (int i = 0; i < count; i++)
        {
            ulong entryAddr = tableBase + (ulong)(i * entrySize);
            if (_image.ReadAt(entryAddr, entrySize) is not { } mem || mem.Length < entrySize) return false;
            long raw = entrySize switch
            {
                1 => signedEntries ? (sbyte)mem.Span[0] : mem.Span[0],
                2 => signedEntries ? BinaryPrimitives.ReadInt16LittleEndian(mem.Span) : BinaryPrimitives.ReadUInt16LittleEndian(mem.Span),
                _ => signedEntries ? BinaryPrimitives.ReadInt32LittleEndian(mem.Span) : BinaryPrimitives.ReadUInt32LittleEndian(mem.Span),
            };
            ulong dest = unchecked(relativeTo + (ulong)(raw * scale));
            var caseBlock = BlockAt(dest);
            if (caseBlock is null) return false;
            cases.Add(caseBlock);
        }
        indexExpr = new Trunc(index!, 32);
        result = new SwitchJump(new Const(0), cases, defaultBlock);
        return true;
    }

    private static Expr Subst(Expr e, Dictionary<int, Expr> env) =>
        ExprUtil.Map(e, n => n is VarRef { Var.Class: RegClass.Int } vr && env.TryGetValue(vr.Var.Reg, out var v) ? v : n);

    private static bool MatchJumpTable(Expr target, out ulong tableBase, out int entrySize, out bool signedEntries, out ulong relativeTo, out int scale, out Expr? index)
    {
        tableBase = 0; entrySize = 0; signedEntries = false; relativeTo = 0; scale = 1; index = null;
        if (target is not Bin { Op: BinOp.Add } add) return false;

        foreach (var (baseSide, loadSide) in new[] { (add.A, add.B), (add.B, add.A) })
        {
            if (Simplify.Fold(baseSide) is not Const baseConst) continue;
            Expr l = loadSide;
            int mult = 1;
            if (l is Bin { Op: BinOp.Shl, B: Const sh } shl) { mult = 1 << (int)sh.Value; l = shl.A; }

            while (l is Ext or Trunc) l = l is Ext x ? x.A : ((Trunc)l).A;
            if (l is not Load load) continue;
            if (!SplitIndexedAddress(load.Addr, load.Bytes, out ulong tb, out Expr? idx)) continue;
            tableBase = tb;
            entrySize = load.Bytes;
            signedEntries = load.Signed;
            relativeTo = (ulong)baseConst.Value;
            scale = mult;
            index = idx;
            return true;
        }
        return false;
    }

    private static bool SplitIndexedAddress(Expr addr, int entryBytes, out ulong tableBase, out Expr? index)
    {
        tableBase = 0; index = null;
        if (Simplify.Fold(addr) is not Bin { Op: BinOp.Add } add) return false;
        foreach (var (c, rest) in new[] { (add.A, add.B), (add.B, add.A) })
        {
            if (Simplify.Fold(c) is not Const tc) continue;
            Expr idx = rest;
            if (idx is Bin { Op: BinOp.Shl, B: Const sh } shl && (1 << (int)sh.Value) == entryBytes) idx = shl.A;
            else if (entryBytes != 1) continue;
            while (idx is Ext or Trunc) idx = idx is Ext x ? x.A : ((Trunc)idx).A;
            tableBase = (ulong)tc.Value;
            index = idx;
            return true;
        }
        return false;
    }

    private bool FindBound(Block pred, CondJump conditionalJump, Block dispatch, Expr index, out int count, out Block? defaultBlock)
    {
        count = 0; defaultBlock = null;
        if (conditionalJump.Cond is not CcOf cc) return false;

        int flagsAt = -1;
        for (int i = 0; i < pred.Stmts.Count; i++)
            if (pred.Stmts[i] is Assign { Dst.Class: RegClass.Flags }) flagsAt = i;
        if (flagsAt < 0) return false;
        if (((Assign)pred.Stmts[flagsAt]).Value is not FlagsSub fs) return false;
        if (Simplify.Fold(fs.B) is not Const bound) return false;

        var compared = Strip(fs.A);
        var wanted = Strip(index);
        if (compared is not VarRef cv || wanted is not VarRef iv || cv.Var.Class != iv.Var.Class || cv.Var.Reg != iv.Var.Reg) return false;
        for (int i = flagsAt + 1; i < pred.Stmts.Count; i++)
            if (pred.Stmts[i].Defs().Any(d => d.Class == cv.Var.Class && d.Reg == cv.Var.Reg)) return false;
        foreach (var statement in dispatch.Stmts)
        {
            if (statement is Assign a && a.Dst.Class == cv.Var.Class && a.Dst.Reg == cv.Var.Reg) break;
        }

        bool dispatchOnFalse = conditionalJump.IfFalse == dispatch;
        Block other = dispatchOnFalse ? conditionalJump.IfTrue : conditionalJump.IfFalse;
        long n = bound.Value;
        if (dispatchOnFalse)
        {
            switch (cc.Cc)
            {
                case Cc.Hi or Cc.Gt: count = (int)n + 1; break;
                case Cc.Hs or Cc.Ge: count = (int)n; break;
                default: return false;
            }
        }
        else
        {
            switch (cc.Cc)
            {
                case Cc.Ls or Cc.Le: count = (int)n + 1; break;
                case Cc.Lo or Cc.Lt: count = (int)n; break;
                default: return false;
            }
        }
        defaultBlock = other;
        return count > 0;
    }

    private static Expr Strip(Expr e)
    {
        while (true)
        {
            if (e is Ext x) e = x.A;
            else if (e is Trunc t) e = t.A;
            else return e;
        }
    }

    private void FinalizeGraph()
    {
        foreach (var block in _fn.Blocks)
        {
            block.Succs.Clear();
            block.Preds.Clear();
        }
        foreach (var linkBlock in _fn.Blocks)
        {
            switch (linkBlock.Term)
            {
                case Jump j: Link(linkBlock, j.Target); break;
                case CondJump c: Link(linkBlock, c.IfTrue); if (c.IfFalse != c.IfTrue) Link(linkBlock, c.IfFalse); break;
                case SwitchJump s:
                    foreach (var caseBlock in s.Cases) Link(linkBlock, caseBlock);
                    Link(linkBlock, s.Default);
                    break;
            }
            if (linkBlock.Unwind is { } pad) Link(linkBlock, pad);
        }

        var reach = new HashSet<Block>();
        var stack = new Stack<Block>();
        stack.Push(_fn.Entry);
        while (stack.Count > 0)
        {
            DecompileBudget.Check();
            var pendingBlock = stack.Pop();
            if (!reach.Add(pendingBlock)) continue;
            foreach (var successor in pendingBlock.Succs) stack.Push(successor);
        }
        int dropped = _fn.Blocks.Count - reach.Count;
        if (dropped > 0)
        {
            _fn.Blocks.RemoveAll(b => !reach.Contains(b));
            foreach (var predecessorOwner in _fn.Blocks) predecessorOwner.Preds.RemoveAll(p => !reach.Contains(p));
            _fn.Notes.Add($"{dropped} unreachable block(s) omitted");
        }
        for (int i = 0; i < _fn.Blocks.Count; i++) _fn.Blocks[i].Index = i;
    }

    private static void Link(Block from, Block to)
    {
        if (!from.Succs.Contains(to)) from.Succs.Add(to);
        if (!to.Preds.Contains(from)) to.Preds.Add(from);
    }
}
