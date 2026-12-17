namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static uint? MultiplyEncoding(string mnemonic, List<string> operands)
    {
        switch (mnemonic)
        {
            case "mneg":
                RequireOperands(mnemonic, operands, 3);
                var negated = Reg(operands[0]);
                if (negated.IsSp || Reg(operands[1]).IsSp || Reg(operands[2]).IsSp) throw new AsmException("mneg cannot use sp");
                return MultiplyAdd(0x1B008000u, negated, Reg(operands[1]), Reg(operands[2]), new Register(31, negated.Wide, false));
            case "smull" or "umull":
                RequireOperands(mnemonic, operands, 3);
                return LongMultiply(mnemonic == "smull" ? 0x9B207C00u : 0x9BA07C00u, Reg(operands[0]), Reg(operands[1]), Reg(operands[2]), new Register(31, true, false));
            case "smaddl" or "umaddl" or "smsubl" or "umsubl":
                RequireOperands(mnemonic, operands, 4);
                uint opcode = mnemonic switch { "smaddl" => 0x9B200000u, "umaddl" => 0x9BA00000u, "smsubl" => 0x9B208000u, _ => 0x9BA08000u };
                return LongMultiply(opcode, Reg(operands[0]), Reg(operands[1]), Reg(operands[2]), Reg(operands[3]));
            case "smulh" or "umulh":
                RequireOperands(mnemonic, operands, 3);
                var high = Reg(operands[0]);
                var highFirst = Reg(operands[1]);
                var highSecond = Reg(operands[2]);
                if (!high.Wide || !highFirst.Wide || !highSecond.Wide) throw new AsmException($"{mnemonic} takes three x registers");
                if (high.IsSp || highFirst.IsSp || highSecond.IsSp) throw new AsmException($"{mnemonic} cannot use sp");
                return (mnemonic == "smulh" ? 0x9B407C00u : 0x9BC07C00u) | highSecond.Num << 16 | highFirst.Num << 5 | high.Num;
            default:
                return null;
        }
    }

    private static uint LongMultiply(uint opcode, Register destination, Register first, Register second, Register addend)
    {
        if (!destination.Wide || !addend.Wide) throw new AsmException("the destination and addend of a long multiply are x registers");
        if (first.Wide || second.Wide) throw new AsmException("the two multiplied registers of a long multiply are w registers");
        if (destination.IsSp || first.IsSp || second.IsSp || addend.IsSp) throw new AsmException("long multiply cannot use sp");
        return opcode | second.Num << 16 | addend.Num << 10 | first.Num << 5 | destination.Num;
    }
}
