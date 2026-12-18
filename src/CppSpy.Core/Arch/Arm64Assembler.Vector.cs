using System.Globalization;

namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static uint? VectorEncoding(string mnemonic, List<string> operands)
    {
        switch (mnemonic)
        {
            case "fmul" or "fmla" or "fmls" when operands.Count == 3 && operands[2].Contains('['):
                return VectorByElement(mnemonic, operands);
            case "fadd" or "fsub" or "fmul" or "fdiv" or "fmax" or "fmin" or "fmaxnm" or "fminnm" or "fabd" or "fcmeq" or "fcmge" or "fcmgt" or "fmla" or "fmls" or "add" or "sub":
                return VectorThreeSame(mnemonic, operands);
            case "and" or "orr" or "eor" or "bic" or "orn" or "bsl" or "bit" or "bif":
                return VectorLogical(mnemonic, operands);
            case "zip1" or "zip2" or "uzp1" or "uzp2" or "trn1" or "trn2":
                return VectorPermute(mnemonic, operands);
            case "ext": return VectorExtract(operands);
            case "xtn" or "xtn2": return VectorNarrow(mnemonic, operands);
            case "fneg" or "fabs" or "fsqrt" or "fcvtzs" or "fcvtzu" or "scvtf" or "ucvtf": return VectorTwoRegister(mnemonic, operands);
            case "cmeq" or "cmgt" or "cmge" when operands.Count == 3 && IsImm(operands[2]): return VectorCompareZero(mnemonic, operands);
            case "cmlt" or "cmle": return VectorCompareZero(mnemonic, operands);
            case "cmeq" or "cmgt" or "cmge" or "cmhi" or "cmhs" or "cmtst" or "sshl" or "ushl":
                return VectorIntegerCompare(mnemonic, operands);
            case "shl" or "sshr" or "ushr": return VectorShiftImmediate(mnemonic, operands);
            case "rev64" or "cnt": return VectorReverseOrCount(mnemonic, operands);
            case "fmov": return VectorFloatImmediate(operands);
            default: return null;
        }
    }

    private static void RequireArrangement(string mnemonic, params string[] suffixes)
    {
        if (suffixes.Any(suffix => suffix != suffixes[0])) throw new AsmException($"{mnemonic} needs vectors with the same arrangement");
    }

    private static uint VectorThreeSame(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 3);
        var destination = VectorOperand(operands[0]);
        var first = VectorOperand(operands[1]);
        var second = VectorOperand(operands[2]);
        RequireArrangement(mnemonic, destination.Suffix, first.Suffix, second.Suffix);
        uint quad = Arrangement(destination.Suffix, out _, out uint size);
        if (mnemonic is "add" or "sub")
        {
            if (destination.Suffix == "1d") throw new AsmException($"{mnemonic} takes .8b to .2d, not .1d");
            uint integerSub = mnemonic == "sub" ? 0x20000000u : 0;
            return 0x0E208400u | quad << 30 | integerSub | size << 22 | second.Num << 16 | first.Num << 5 | destination.Num;
        }
        uint sizeBit = destination.Suffix switch
        {
            "2s" or "4s" => 0u,
            "2d" => 1u,
            _ => throw new AsmException($"{mnemonic} takes .2s, .4s or .2d, got .{destination.Suffix}"),
        };
        var (unsigned, high, opcode) = mnemonic switch
        {
            "fmla" => (0u, 0u, 0b11001u),
            "fmls" => (0u, 1u, 0b11001u),
            "fadd" => (0u, 0u, 0b11010u),
            "fsub" => (0u, 1u, 0b11010u),
            "fmul" => (1u, 0u, 0b11011u),
            "fdiv" => (1u, 0u, 0b11111u),
            "fmax" => (0u, 0u, 0b11110u),
            "fmin" => (0u, 1u, 0b11110u),
            "fmaxnm" => (0u, 0u, 0b11000u),
            "fminnm" => (0u, 1u, 0b11000u),
            "fabd" => (1u, 1u, 0b11010u),
            "fcmeq" => (0u, 0u, 0b11100u),
            "fcmge" => (1u, 0u, 0b11100u),
            _ => (1u, 1u, 0b11100u),
        };
        return 0x0E200400u | quad << 30 | unsigned << 29 | high << 23 | sizeBit << 22 | second.Num << 16 | opcode << 11 | first.Num << 5 | destination.Num;
    }

    private static uint VectorByElement(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 3);
        var destination = VectorOperand(operands[0]);
        var first = VectorOperand(operands[1]);
        var element = ElementOperand(operands[2]);
        RequireArrangement(mnemonic, destination.Suffix, first.Suffix);
        uint quad = Arrangement(destination.Suffix, out _, out _);
        uint sizeBit = destination.Suffix switch
        {
            "2s" or "4s" => 0u,
            "2d" => 1u,
            _ => throw new AsmException($"{mnemonic} takes .2s, .4s or .2d, got .{destination.Suffix}"),
        };
        if (element.Size != (sizeBit == 0 ? 2u : 3u)) throw new AsmException($"{mnemonic} .{destination.Suffix} needs {(sizeBit == 0 ? "an s" : "a d")} element");
        uint index = element.Index, high, low;
        if (sizeBit == 0)
        {
            if (element.Num > 15) throw new AsmException($"{mnemonic} with .s elements takes v0 to v15 as the second source, got v{element.Num}");
            high = index >> 1;
            low = index & 1;
        }
        else
        {
            high = index;
            low = 0;
        }
        uint opcode = mnemonic switch { "fmla" => 0b0001u, "fmls" => 0b0101u, _ => 0b1001u };
        return 0x0F800000u | quad << 30 | sizeBit << 22 | low << 21 | element.Num << 16 | opcode << 12 | high << 11 | first.Num << 5 | destination.Num;
    }

    private static uint VectorLogical(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 3);
        var destination = VectorOperand(operands[0]);
        var first = VectorOperand(operands[1]);
        var second = VectorOperand(operands[2]);
        RequireArrangement(mnemonic, destination.Suffix, first.Suffix, second.Suffix);
        if (destination.Suffix is not ("8b" or "16b")) throw new AsmException($"{mnemonic} takes .8b or .16b, got .{destination.Suffix}");
        uint quad = Arrangement(destination.Suffix, out _, out _);
        uint word = mnemonic switch
        {
            "and" => 0x0E201C00u,
            "bic" => 0x0E601C00u,
            "orr" => 0x0EA01C00u,
            "orn" => 0x0EE01C00u,
            "eor" => 0x2E201C00u,
            "bsl" => 0x2E601C00u,
            "bit" => 0x2EA01C00u,
            _ => 0x2EE01C00u,
        };
        return word | quad << 30 | second.Num << 16 | first.Num << 5 | destination.Num;
    }

    private static uint VectorTwoRegister(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 2);
        var destination = VectorOperand(operands[0]);
        var source = VectorOperand(operands[1]);
        RequireArrangement(mnemonic, destination.Suffix, source.Suffix);
        uint quad = Arrangement(destination.Suffix, out _, out _);
        uint sizeBit = destination.Suffix switch
        {
            "2s" or "4s" => 0u,
            "2d" => 1u,
            _ => throw new AsmException($"{mnemonic} takes .2s, .4s or .2d, got .{destination.Suffix}"),
        };
        var (unsigned, high, opcode) = mnemonic switch
        {
            "fabs" => (0u, 1u, 0b01111u),
            "fneg" => (1u, 1u, 0b01111u),
            "fsqrt" => (1u, 1u, 0b11111u),
            "fcvtzs" => (0u, 1u, 0b11011u),
            "fcvtzu" => (1u, 1u, 0b11011u),
            "scvtf" => (0u, 0u, 0b11101u),
            _ => (1u, 0u, 0b11101u),
        };
        return 0x0E200800u | quad << 30 | unsigned << 29 | high << 23 | sizeBit << 22 | opcode << 12 | source.Num << 5 | destination.Num;
    }

    private static uint VectorFloatImmediate(List<string> operands)
    {
        RequireOperands("fmov", operands, 2);
        var destination = VectorOperand(operands[0]);
        if (!IsImm(operands[1])) throw new AsmException($"fmov on a vector takes a float immediate, got {operands[1]}");
        uint quad = Arrangement(destination.Suffix, out _, out _);
        uint op = destination.Suffix switch
        {
            "2s" or "4s" => 0u,
            "2d" => 1u,
            _ => throw new AsmException($"fmov on a vector takes .2s, .4s or .2d, got .{destination.Suffix}"),
        };
        uint imm8 = FloatImmediateByte(operands[1]);
        return 0x0F00F400u | quad << 30 | op << 29 | (imm8 >> 5) << 16 | (imm8 & 0x1F) << 5 | destination.Num;
    }

    private static uint VectorPermute(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 3);
        var destination = VectorOperand(operands[0]);
        var first = VectorOperand(operands[1]);
        var second = VectorOperand(operands[2]);
        RequireArrangement(mnemonic, destination.Suffix, first.Suffix, second.Suffix);
        if (destination.Suffix == "1d") throw new AsmException($"{mnemonic} takes .8b to .2d, not .1d");
        uint quad = Arrangement(destination.Suffix, out _, out uint size);
        uint opcode = mnemonic switch { "uzp1" => 1u, "trn1" => 2u, "zip1" => 3u, "uzp2" => 5u, "trn2" => 6u, _ => 7u };
        return 0x0E000800u | quad << 30 | size << 22 | second.Num << 16 | opcode << 12 | first.Num << 5 | destination.Num;
    }

    private static uint VectorExtract(List<string> operands)
    {
        RequireOperands("ext", operands, 4);
        var destination = VectorOperand(operands[0]);
        var first = VectorOperand(operands[1]);
        var second = VectorOperand(operands[2]);
        RequireArrangement("ext", destination.Suffix, first.Suffix, second.Suffix);
        if (destination.Suffix is not ("8b" or "16b")) throw new AsmException($"ext takes .8b or .16b, got .{destination.Suffix}");
        uint quad = Arrangement(destination.Suffix, out _, out _);
        long index = ParseImm(operands[3]);
        int limit = quad == 1 ? 16 : 8;
        if (index < 0 || index >= limit) throw new AsmException($"ext index {index} must be 0..{limit - 1} for .{destination.Suffix}");
        return 0x2E000000u | quad << 30 | second.Num << 16 | (uint)index << 11 | first.Num << 5 | destination.Num;
    }

    private static uint VectorNarrow(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 2);
        var destination = VectorOperand(operands[0]);
        var source = VectorOperand(operands[1]);
        var (quad, size, expected) = (mnemonic, destination.Suffix) switch
        {
            ("xtn", "8b") => (0u, 0u, "8h"),
            ("xtn", "4h") => (0u, 1u, "4s"),
            ("xtn", "2s") => (0u, 2u, "2d"),
            ("xtn2", "16b") => (1u, 0u, "8h"),
            ("xtn2", "8h") => (1u, 1u, "4s"),
            ("xtn2", "4s") => (1u, 2u, "2d"),
            _ => throw new AsmException($"{mnemonic} cannot narrow to .{destination.Suffix}"),
        };
        if (source.Suffix != expected) throw new AsmException($"{mnemonic} .{destination.Suffix} needs source .{expected}, got .{source.Suffix}");
        return 0x0E212800u | quad << 30 | size << 22 | source.Num << 5 | destination.Num;
    }

    private static uint ScalarDuplicate(List<string> operands)
    {
        RequireOperands("mov", operands, 2);
        var destination = Scalar(operands[0]);
        var element = ElementOperand(operands[1]);
        uint expected = destination.Kind == 'd' ? 3u : 2u;
        if (element.Size != expected) throw new AsmException($"mov {destination.Kind}-register needs a .{(expected == 3 ? "d" : "s")} element");
        uint imm5 = (element.Index << (int)(expected + 1)) | (1u << (int)expected);
        return 0x5E000400u | imm5 << 16 | element.Num << 5 | destination.Num;
    }

    private static uint VectorToGeneral(List<string> operands)
    {
        RequireOperands("umov", operands, 2);
        var destination = Reg(operands[0]);
        if (destination.IsSp) throw new AsmException("umov cannot write sp");
        var element = ElementOperand(operands[1]);
        if (destination.Wide != (element.Size == 3)) throw new AsmException($"umov to {(destination.Wide ? "x" : "w")} needs {(element.Size == 3 ? "a d element" : "a b, h or s element")}");
        uint imm5 = (element.Index << (int)(element.Size + 1)) | (1u << (int)element.Size);
        return (destination.Wide ? 0x40000000u : 0) | 0x0E003C00u | imm5 << 16 | element.Num << 5 | destination.Num;
    }
}
