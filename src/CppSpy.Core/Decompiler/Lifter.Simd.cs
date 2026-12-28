using CppSpy.Core.Arch;

namespace CppSpy.Core.Decompiler;

public sealed partial class Lifter
{
    private bool LiftPermute(ulong pc, uint word)
    {
        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F), rm = (int)((word >> 16) & 0x1F);
        bool q = ((word >> 30) & 1) != 0;
        if (((word >> 22) & 3) != 2) return false;
        int lanes = q ? 4 : 2, half = lanes / 2;
        var picks = new List<(bool FromM, int Index)>();
        switch ((word >> 12) & 7)
        {
            case 0b011:
                for (int i = 0; i < half; i++) { picks.Add((false, i)); picks.Add((true, i)); }
                break;
            case 0b111:
                for (int i = 0; i < half; i++) { picks.Add((false, half + i)); picks.Add((true, half + i)); }
                break;
            case 0b001:
                for (int i = 0; i < half; i++) picks.Add((false, 2 * i));
                for (int i = 0; i < half; i++) picks.Add((true, 2 * i));
                break;
            case 0b101:
                for (int i = 0; i < half; i++) picks.Add((false, 2 * i + 1));
                for (int i = 0; i < half; i++) picks.Add((true, 2 * i + 1));
                break;
            case 0b010:
                for (int i = 0; i < half; i++) { picks.Add((false, 2 * i)); picks.Add((true, 2 * i)); }
                break;
            case 0b110:
                for (int i = 0; i < half; i++) { picks.Add((false, 2 * i + 1)); picks.Add((true, 2 * i + 1)); }
                break;
            default:
                return false;
        }
        EmitLanes(pc, rd, picks.Select(p => (p.FromM ? rm : rn, p.Index)).ToList());
        return true;
    }

    private bool LiftExt(ulong pc, uint word)
    {
        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F), rm = (int)((word >> 16) & 0x1F);
        bool q = ((word >> 30) & 1) != 0;
        int imm = (int)((word >> 11) & 0xF);
        int lanes = q ? 4 : 2;
        if ((!q && imm > 7) || imm % 4 != 0) return false;
        int shift = imm / 4;
        var picks = new List<(int Reg, int Index)>();
        for (int i = 0; i < lanes; i++)
        {
            int index = i + shift;
            picks.Add(index < lanes ? (rn, index) : (rm, index - lanes));
        }
        EmitLanes(pc, rd, picks);
        return true;
    }

    private void EmitLanes(ulong pc, int rd, List<(int Reg, int Index)> picks)
    {
        var lanes = new List<Expr>();
        foreach (var (reg, index) in picks) lanes.Add(new Lane(new VarRef(V(reg)), index));
        while (lanes.Count < 4) lanes.Add(new FConst(0, false));
        Emit(new Assign(V(rd), new Pack(lanes)), pc);
    }

    private bool LiftCompare(ulong pc, uint word)
    {
        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F), rm = (int)((word >> 16) & 0x1F);
        bool q = ((word >> 30) & 1) != 0;
        bool u = ((word >> 29) & 1) != 0, hi = ((word >> 23) & 1) != 0;
        uint opcode = (word >> 11) & 0x1F;
        bool absolute = opcode == 0b11101;
        Cc cc;
        if (!u && !hi && opcode == 0b11100) cc = Cc.Eq;
        else if (u && !hi && opcode == 0b11100) cc = Cc.Ge;
        else if (u && hi && opcode == 0b11100) cc = Cc.Gt;
        else if (u && !hi && absolute) cc = Cc.Ge;
        else if (u && hi && absolute) cc = Cc.Gt;
        else return false;
        var lanes = new List<Expr>();
        for (int i = 0; i < (q ? 4 : 2); i++)
        {
            Expr a = new Lane(new VarRef(V(rn)), i), b = new Lane(new VarRef(V(rm)), i);
            if (absolute)
            {
                a = new FUn(FOp.Abs, a, false);
                b = new FUn(FOp.Abs, b, false);
            }
            Expr mask = new Select(new Cmp(cc, a, b, 32, true), new Const(-1, 32), new Const(0, 32));
            lanes.Add(new Cvt(CvtKind.BitsToFloat, mask, 32, 32));
        }
        while (lanes.Count < 4) lanes.Add(new FConst(0, false));
        Emit(new Assign(V(rd), new Pack(lanes)), pc);
        return true;
    }

    private bool LiftVectorFpConvert(ulong pc, uint word)
    {
        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F);
        bool q = ((word >> 30) & 1) != 0;
        bool u = ((word >> 29) & 1) != 0, a = ((word >> 23) & 1) != 0;
        if (((word >> 22) & 1) != 0) return false;
        Func<Expr, Expr> lane;
        switch (u, a, (word >> 12) & 0x1F)
        {
            case (false, true, 0b11011): lane = l => new Cvt(CvtKind.FloatToSInt, l, 32, 32); break;
            case (true, true, 0b11011): lane = l => new Cvt(CvtKind.FloatToUInt, l, 32, 32); break;
            case (false, false, 0b11101): lane = l => new Cvt(CvtKind.SIntToFloat, new Cvt(CvtKind.FloatToBits, l, 32, 32), 32, 32); break;
            case (true, false, 0b11101): lane = l => new Cvt(CvtKind.UIntToFloat, new Cvt(CvtKind.FloatToBits, l, 32, 32), 32, 32); break;
            case (false, false, 0b11001): lane = l => new FUn(FOp.Floor, l, false); break;
            case (false, true, 0b11001): lane = l => new FUn(FOp.Trunc, l, false); break;
            case (false, true, 0b11000): lane = l => new FUn(FOp.Ceil, l, false); break;
            default: return false;
        }
        var lanes = new List<Expr>();
        for (int i = 0; i < (q ? 4 : 2); i++)
        {
            Expr value = lane(new Lane(new VarRef(V(rn)), i));
            lanes.Add(value is Cvt { Kind: CvtKind.FloatToSInt or CvtKind.FloatToUInt } ? new Cvt(CvtKind.BitsToFloat, value, 32, 32) : value);
        }
        while (lanes.Count < 4) lanes.Add(new FConst(0, false));
        Emit(new Assign(V(rd), new Pack(lanes)), pc);
        return true;
    }

    private bool LiftVectorLogic(ulong pc, uint word)
    {
        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F), rm = (int)((word >> 16) & 0x1F);
        bool q = ((word >> 30) & 1) != 0;
        bool u = ((word >> 29) & 1) != 0;
        uint size = (word >> 22) & 3;
        var lanes = new List<Expr>();
        for (int i = 0; i < (q ? 4 : 2); i++)
        {
            Expr n = Bits(new Lane(new VarRef(V(rn)), i)), m = Bits(new Lane(new VarRef(V(rm)), i)), d = Bits(new Lane(new VarRef(V(rd)), i));
            Expr value = (u, size) switch
            {
                (false, 0) => LogicBin(BinOp.And, n, m),
                (false, 1) => LogicBin(BinOp.And, n, LogicNot(m)),
                (false, 2) => LogicBin(BinOp.Or, n, m),
                (false, 3) => LogicBin(BinOp.Or, n, LogicNot(m)),
                (true, 0) => LogicBin(BinOp.Xor, n, m),
                (true, 1) => LogicBin(BinOp.Or, LogicBin(BinOp.And, d, n), LogicBin(BinOp.And, LogicNot(d), m)),
                (true, 2) => LogicBin(BinOp.Xor, d, LogicBin(BinOp.And, LogicBin(BinOp.Xor, d, n), m)),
                _ => LogicBin(BinOp.Xor, d, LogicBin(BinOp.And, LogicBin(BinOp.Xor, d, n), LogicNot(m))),
            };
            lanes.Add(new Cvt(CvtKind.BitsToFloat, value, 32, 32));
        }
        while (lanes.Count < 4) lanes.Add(new FConst(0, false));
        Emit(new Assign(V(rd), new Pack(lanes)), pc);
        return true;
    }

    private static Expr Bits(Expr lane) => new Cvt(CvtKind.FloatToBits, lane, 32, 32);

    private static Expr LogicBin(BinOp op, Expr a, Expr b) => new Bin(op, a, b, 32);

    private static Expr LogicNot(Expr a) => new Un(UnOp.Not, a, 32);

    private bool LiftStructure(ulong pc, uint word)
    {
        if (((word >> 12) & 0xF) != 0b0111 || ((word >> 16) & 0x3F) != 0 || ((word >> 23) & 1) != 0 || ((word >> 10) & 3) != 2) return false;
        bool load = ((word >> 22) & 1) != 0, q = ((word >> 30) & 1) != 0;
        int rt = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F);
        int lanes = q ? 4 : 2;
        if (load)
        {
            var values = new List<Expr>();
            for (int i = 0; i < lanes; i++) values.Add(new Load(Address(rn, 4 * i), 4, false, true));
            while (values.Count < 4) values.Add(new FConst(0, false));
            Emit(new Assign(V(rt), new Pack(values)), pc);
            return true;
        }
        for (int i = 0; i < lanes; i++) Emit(new StoreStmt(Address(rn, 4 * i), new Lane(new VarRef(V(rt)), i), 4, true), pc);
        return true;
    }

    private bool LiftSingleStructure(ulong pc, uint word)
    {
        bool post = ((word >> 23) & 1) != 0, load = ((word >> 22) & 1) != 0, q = ((word >> 30) & 1) != 0;
        int rt = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F), rm = (int)((word >> 16) & 0x1F);
        uint opcode = (word >> 13) & 7, size = (word >> 10) & 3;
        bool s = ((word >> 12) & 1) != 0;
        if (((word >> 21) & 1) != 0 || (post ? rm != 31 : rm != 0)) return false;
        if (opcode == 0b100 && size == 0)
        {
            int index = (q ? 2 : 0) | (s ? 1 : 0);
            if (load)
            {
                var values = new List<Expr>();
                for (int i = 0; i < 4; i++) values.Add(new Lane(new VarRef(V(rt)), i));
                values[index] = new Load(Address(rn, 0), 4, false, true);
                Emit(new Assign(V(rt), new Pack(values)), pc);
            }
            else Emit(new StoreStmt(Address(rn, 0), new Lane(new VarRef(V(rt)), index), 4, true), pc);
        }
        else if (opcode == 0b110 && size == 2 && load && !s)
        {
            var value = new Load(Address(rn, 0), 4, false, true);
            var values = new List<Expr>();
            for (int i = 0; i < 4; i++) values.Add(i < (q ? 4 : 2) ? value : new FConst(0, false));
            Emit(new Assign(V(rt), new Pack(values)), pc);
        }
        else return false;
        if (post) MoveBase(pc, rn, 4);
        return true;
    }

    private bool LiftIntegerLanes(ulong pc, uint word)
    {
        int rd = (int)(word & 0x1F), rn = (int)((word >> 5) & 0x1F), rm = (int)((word >> 16) & 0x1F);
        bool q = ((word >> 30) & 1) != 0, u = ((word >> 29) & 1) != 0;
        Func<Expr, Expr, Expr>? lane = (u, (word >> 11) & 0x1F) switch
        {
            (false, 0b10000) => (n, m) => new Bin(BinOp.Add, n, m, 32),
            (true, 0b10000) => (n, m) => new Bin(BinOp.Sub, n, m, 32),
            (false, 0b10011) => (n, m) => new Bin(BinOp.Mul, n, m, 32),
            (false, 0b01100) => (n, m) => new Select(new Cmp(Cc.Gt, n, m, 32), n, m),
            (true, 0b01100) => (n, m) => new Select(new Cmp(Cc.Hi, n, m, 32), n, m),
            (false, 0b01101) => (n, m) => new Select(new Cmp(Cc.Lt, n, m, 32), n, m),
            (true, 0b01101) => (n, m) => new Select(new Cmp(Cc.Lo, n, m, 32), n, m),
            (true, 0b10001) => (n, m) => LaneMask(Cc.Eq, n, m),
            (false, 0b00110) => (n, m) => LaneMask(Cc.Gt, n, m),
            (false, 0b00111) => (n, m) => LaneMask(Cc.Ge, n, m),
            (true, 0b00110) => (n, m) => LaneMask(Cc.Hi, n, m),
            (true, 0b00111) => (n, m) => LaneMask(Cc.Hs, n, m),
            _ => null,
        };
        if (lane is null) return false;
        var lanes = new List<Expr>();
        for (int i = 0; i < (q ? 4 : 2); i++) lanes.Add(new Cvt(CvtKind.BitsToFloat, lane(Bits(new Lane(new VarRef(V(rn)), i)), Bits(new Lane(new VarRef(V(rm)), i))), 32, 32));
        while (lanes.Count < 4) lanes.Add(new FConst(0, false));
        Emit(new Assign(V(rd), new Pack(lanes)), pc);
        return true;
    }

    private static Expr LaneMask(Cc cc, Expr a, Expr b) => new Select(new Cmp(cc, a, b, 32), new Const(-1, 32), new Const(0, 32));
}
