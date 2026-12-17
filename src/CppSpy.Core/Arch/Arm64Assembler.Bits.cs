namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static uint? BitEncoding(string mnemonic, List<string> operands)
    {
        switch (mnemonic)
        {
            case "bfi" or "bfxil" or "ubfiz" or "sbfiz": return BitfieldInsert(mnemonic, operands);
            case "sxtb" or "sxth": return ExtendByte(mnemonic, operands, signed: true);
            case "uxtb" or "uxth": return ExtendByte(mnemonic, operands, signed: false);
            case "ror": return Rotate(operands);
            case "extr": return ExtractBits(operands);
            case "bic" or "bics" or "orn" or "eon": return InvertedLogical(mnemonic, operands);
            case "cinc" or "cinv" or "cneg": return ConditionalIncrement(mnemonic, operands);
            case "ccmp" or "ccmn": return ConditionalCompare(mnemonic, operands);
            case "clz" or "rbit" or "rev" or "rev16" or "rev32": return OneSource(mnemonic, operands);
            default: return null;
        }
    }

    private static uint BitfieldInsert(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 4);
        var destination = Reg(operands[0]);
        var source = Reg(operands[1]);
        RequireSameWidth(destination, source);
        if (destination.IsSp || source.IsSp) throw new AsmException($"{mnemonic} cannot use sp");
        int size = destination.Wide ? 64 : 32;
        long lsb = ParseImm(operands[2]), width = ParseImm(operands[3]);
        if (lsb < 0 || lsb >= size) throw new AsmException($"{mnemonic} lsb {lsb} must be 0..{size - 1}");
        if (width < 1 || width > size - lsb) throw new AsmException($"{mnemonic} width {width} must be 1..{size - lsb} at lsb {lsb}");
        return mnemonic switch
        {
            "bfi" => Bitfield(0x33000000u, destination, source, (uint)((size - lsb) % size), (uint)(width - 1)),
            "bfxil" => Bitfield(0x33000000u, destination, source, (uint)lsb, (uint)(lsb + width - 1)),
            "ubfiz" => Bitfield(0x53000000u, destination, source, (uint)((size - lsb) % size), (uint)(width - 1)),
            _ => Bitfield(0x13000000u, destination, source, (uint)((size - lsb) % size), (uint)(width - 1)),
        };
    }

    private static uint ExtendByte(string mnemonic, List<string> operands, bool signed)
    {
        RequireOperands(mnemonic, operands, 2);
        var destination = Reg(operands[0]);
        var source = Reg(operands[1]);
        if (destination.IsSp || source.IsSp) throw new AsmException($"{mnemonic} cannot use sp");
        if (source.Wide) throw new AsmException($"{mnemonic} takes a w source register, got {operands[1]}");
        if (!signed && destination.Wide) throw new AsmException($"{mnemonic} takes a w destination register, got {operands[0]}");
        uint width = mnemonic.EndsWith('b') ? 7u : 15u;
        return Bitfield(signed ? 0x13000000u : 0x53000000u, destination, source, 0, width);
    }

    private static uint? Rotate(List<string> operands)
    {
        if (operands.Count == 3 && IsImm(operands[2]))
        {
            var destination = Reg(operands[0]);
            var source = Reg(operands[1]);
            return ExtractRegisters(destination, source, source, ParseImm(operands[2]));
        }
        RequireOperands("ror", operands, 3);
        var rotated = Reg(operands[0]);
        var rotatedSource = Reg(operands[1]);
        return DataProcessing2Source(0x1AC02C00u, rotated, rotatedSource, Reg(operands[2]));
    }

    private static uint ExtractBits(List<string> operands)
    {
        RequireOperands("extr", operands, 4);
        return ExtractRegisters(Reg(operands[0]), Reg(operands[1]), Reg(operands[2]), ParseImm(operands[3]));
    }

    private static uint ExtractRegisters(Register destination, Register first, Register second, long lsb)
    {
        RequireSameWidth(destination, first, second);
        if (destination.IsSp || first.IsSp || second.IsSp) throw new AsmException("extr and ror cannot use sp");
        int size = destination.Wide ? 64 : 32;
        if (lsb < 0 || lsb >= size) throw new AsmException($"shift {lsb} must be 0..{size - 1} for a {(destination.Wide ? "x" : "w")} register");
        return (destination.Wide ? 0x80400000u : 0) | 0x13800000u | second.Num << 16 | (uint)lsb << 10 | first.Num << 5 | destination.Num;
    }

    private static uint InvertedLogical(string mnemonic, List<string> operands)
    {
        if (operands.Count is < 3 or > 4) throw new AsmException($"{mnemonic} takes three registers and an optional shift, got {operands.Count} operands");
        uint opcode = mnemonic switch { "bic" => 0x0A200000u, "bics" => 0x6A200000u, "orn" => 0x2A200000u, _ => 0x4A200000u };
        return LogicalReg(opcode, Reg(operands[0]), Reg(operands[1]), Reg(operands[2]), operands.Count > 3 ? operands[3] : null);
    }

    private static uint ConditionalIncrement(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 3);
        var destination = Reg(operands[0]);
        var source = Reg(operands[1]);
        if (destination.IsSp || source.IsSp) throw new AsmException($"{mnemonic} cannot use sp");
        uint condition = ConditionCode(operands[2]);
        if (condition >= 14) throw new AsmException($"{mnemonic} cannot use condition al or nv");
        uint opcode = mnemonic switch { "cinc" => 0x1A800400u, "cinv" => 0x5A800000u, _ => 0x5A800400u };
        return ConditionalSelect(opcode, destination, source, source, condition ^ 1u);
    }

    private static uint ConditionalCompare(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 4);
        var first = Reg(operands[0]);
        if (first.IsSp) throw new AsmException($"{mnemonic} cannot use sp");
        long flags = ParseImm(operands[2]);
        if (flags is < 0 or > 15) throw new AsmException($"nzcv {flags} must be 0..15");
        uint condition = ConditionCode(operands[3]);
        uint opcode = (first.Wide ? 0x80000000u : 0) | (mnemonic == "ccmp" ? 0x7A400000u : 0x3A400000u);
        if (IsImm(operands[1]))
        {
            long value = ParseImm(operands[1]);
            if (value is < 0 or > 31) throw new AsmException($"immediate {value} must be 0..31");
            return opcode | 0x800u | (uint)value << 16 | condition << 12 | first.Num << 5 | (uint)flags;
        }
        var second = Reg(operands[1]);
        RequireSameWidth(first, second);
        if (second.IsSp) throw new AsmException($"{mnemonic} cannot use sp");
        return opcode | second.Num << 16 | condition << 12 | first.Num << 5 | (uint)flags;
    }

    private static uint OneSource(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 2);
        var destination = Reg(operands[0]);
        var source = Reg(operands[1]);
        RequireSameWidth(destination, source);
        if (destination.IsSp || source.IsSp) throw new AsmException($"{mnemonic} cannot use sp");
        if (mnemonic == "rev32" && !destination.Wide) throw new AsmException("rev32 takes x registers");
        uint opcode = mnemonic switch
        {
            "rbit" => 0u,
            "rev16" => 1u,
            "rev32" => 2u,
            "clz" => 4u,
            _ => destination.Wide ? 3u : 2u,
        };
        return (destination.Wide ? 0xDAC00000u : 0x5AC00000u) | opcode << 10 | source.Num << 5 | destination.Num;
    }
}
