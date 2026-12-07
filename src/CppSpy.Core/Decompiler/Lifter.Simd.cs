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
}
