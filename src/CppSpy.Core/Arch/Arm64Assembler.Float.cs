using System.Globalization;

namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static uint? FloatEncoding(string mnemonic, List<string> operands)
    {
        switch (mnemonic)
        {
            case "fmov": return FloatMove(operands);
            case "fadd" or "fsub" or "fmul" or "fdiv" or "fnmul" or "fmax" or "fmin" or "fmaxnm" or "fminnm":
                return FloatTwoSource(mnemonic, operands);
            case "fabd": return FloatAbsoluteDifference(operands);
            case "fneg" or "fabs" or "fsqrt" or "frintn" or "frintp" or "frintm" or "frintz" or "frinta" or "frintx" or "frinti":
                return FloatOneSource(mnemonic, operands);
            case "fcvt": return FloatConvertPrecision(operands);
            case "fcmp" or "fcmpe": return FloatCompare(mnemonic, operands);
            case "fccmp" or "fccmpe": return FloatConditionalCompare(mnemonic, operands);
            case "fcsel": return FloatConditionalSelect(operands);
            case "fcvtzs" or "fcvtzu" or "fcvtms" or "fcvtmu" or "fcvtps" or "fcvtpu" or "fcvtns" or "fcvtnu" or "fcvtas" or "fcvtau":
                return FloatToInteger(mnemonic, operands);
            case "scvtf" or "ucvtf": return IntegerToFloat(mnemonic, operands);
            case "fmadd" or "fmsub" or "fnmadd" or "fnmsub": return FloatMultiplyAdd(mnemonic, operands);
            default: return null;
        }
    }

    private static uint ScalarType(FpRegister register) => register.Kind switch
    {
        's' => 0u,
        'd' => 1u,
        _ => throw new AsmException($"expected an s or d register, got {register.Kind}{register.Num}"),
    };

    private static FpRegister Scalar(string text)
    {
        var register = FpReg(text);
        ScalarType(register);
        return register;
    }

    private static void RequireSameKind(params FpRegister[] registers)
    {
        if (registers.Any(register => register.Kind != registers[0].Kind)) throw new AsmException("float registers must all be s or all be d");
    }

    private static void RequireOperands(string mnemonic, List<string> operands, int count)
    {
        if (operands.Count != count) throw new AsmException($"{mnemonic} takes {count} operands, got {operands.Count}");
    }

    private static uint FloatMove(List<string> operands)
    {
        RequireOperands("fmov", operands, 2);
        string source = operands[1];
        if (IsFpRegister(operands[0]))
        {
            var destination = Scalar(operands[0]);
            if (IsImm(source)) return FloatMoveImmediate(destination, source);
            if (IsFpRegister(source))
            {
                var fromFp = Scalar(source);
                RequireSameKind(destination, fromFp);
                return 0x1E204000u | ScalarType(destination) << 22 | fromFp.Num << 5 | destination.Num;
            }
            return FloatGeneralMove(Reg(source), destination, toGeneral: false);
        }
        if (!IsFpRegister(source)) throw new AsmException("fmov takes two registers, a register and a float register, or a float immediate");
        return FloatGeneralMove(Reg(operands[0]), Scalar(source), toGeneral: true);
    }

    private static uint FloatGeneralMove(Register general, FpRegister fp, bool toGeneral)
    {
        if (general.IsSp) throw new AsmException("fmov cannot use sp");
        if (general.Wide != (fp.Kind == 'd')) throw new AsmException($"fmov needs a w register with s, or an x register with d");
        uint sign = general.Wide ? 0x80000000u : 0;
        uint ftype = ScalarType(fp) << 22;
        return toGeneral
            ? sign | 0x1E260000u | ftype | fp.Num << 5 | general.Num
            : sign | 0x1E270000u | ftype | general.Num << 5 | fp.Num;
    }

    private static uint FloatMoveImmediate(FpRegister destination, string text) =>
        0x1E201000u | ScalarType(destination) << 22 | FloatImmediateByte(text) << 13 | destination.Num;

    private static uint FloatImmediateByte(string text)
    {
        if (!double.TryParse(text.TrimStart('#'), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            throw new AsmException($"fmov immediate {text} is not a number");
        for (uint imm8 = 0; imm8 < 256; imm8++)
            if (ExpandFloatImmediate(imm8) == value) return imm8;
        throw new AsmException($"fmov immediate {text} cannot be encoded; use a value with few significant bits such as 1.0, 1.5, 2.0 or -0.125");
    }

    private static double ExpandFloatImmediate(uint imm8)
    {
        ulong b = (imm8 >> 6) & 1;
        ulong exponent = (b ^ 1) << 10 | (b == 1 ? 0xFFUL : 0UL) << 2 | ((imm8 >> 5) & 1) << 1 | ((imm8 >> 4) & 1);
        ulong bits = (ulong)((imm8 >> 7) & 1) << 63 | exponent << 52 | (ulong)(imm8 & 0xF) << 48;
        return BitConverter.Int64BitsToDouble((long)bits);
    }

    private static uint FloatTwoSource(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 3);
        var destination = Scalar(operands[0]);
        var first = Scalar(operands[1]);
        var second = Scalar(operands[2]);
        RequireSameKind(destination, first, second);
        uint opcode = mnemonic switch
        {
            "fmul" => 0u,
            "fdiv" => 1u,
            "fadd" => 2u,
            "fsub" => 3u,
            "fmax" => 4u,
            "fmin" => 5u,
            "fmaxnm" => 6u,
            "fminnm" => 7u,
            _ => 8u,
        };
        return 0x1E200800u | ScalarType(destination) << 22 | second.Num << 16 | opcode << 12 | first.Num << 5 | destination.Num;
    }

    private static uint FloatAbsoluteDifference(List<string> operands)
    {
        RequireOperands("fabd", operands, 3);
        var destination = Scalar(operands[0]);
        var first = Scalar(operands[1]);
        var second = Scalar(operands[2]);
        RequireSameKind(destination, first, second);
        return 0x7EA0D400u | ScalarType(destination) << 22 | second.Num << 16 | first.Num << 5 | destination.Num;
    }

    private static uint FloatOneSource(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 2);
        var destination = Scalar(operands[0]);
        var source = Scalar(operands[1]);
        RequireSameKind(destination, source);
        uint opcode = mnemonic switch
        {
            "fabs" => 1u,
            "fneg" => 2u,
            "fsqrt" => 3u,
            "frintn" => 8u,
            "frintp" => 9u,
            "frintm" => 10u,
            "frintz" => 11u,
            "frinta" => 12u,
            "frintx" => 14u,
            "frinti" => 15u,
            _ => throw new AsmException($"unsupported instruction '{mnemonic}'"),
        };
        return 0x1E204000u | ScalarType(destination) << 22 | opcode << 15 | source.Num << 5 | destination.Num;
    }

    private static uint FloatConvertPrecision(List<string> operands)
    {
        RequireOperands("fcvt", operands, 2);
        var destination = Scalar(operands[0]);
        var source = Scalar(operands[1]);
        if (destination.Kind == source.Kind) throw new AsmException("fcvt needs registers of two different sizes, such as s and d");
        uint opcode = destination.Kind == 'd' ? 5u : 4u;
        return 0x1E204000u | ScalarType(source) << 22 | opcode << 15 | source.Num << 5 | destination.Num;
    }

    private static uint FloatCompare(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 2);
        var first = Scalar(operands[0]);
        uint signal = mnemonic == "fcmpe" ? 0x10u : 0;
        if (IsFpRegister(operands[1]))
        {
            var second = Scalar(operands[1]);
            RequireSameKind(first, second);
            return 0x1E202000u | ScalarType(first) << 22 | second.Num << 16 | first.Num << 5 | signal;
        }
        if (!IsImm(operands[1]) || !double.TryParse(operands[1].TrimStart('#'), NumberStyles.Float, CultureInfo.InvariantCulture, out double zero) || zero != 0)
            throw new AsmException($"{mnemonic} compares with a float register or #0.0, got {operands[1]}");
        return 0x1E202008u | ScalarType(first) << 22 | first.Num << 5 | signal;
    }

    private static uint FloatConditionalCompare(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 4);
        var first = Scalar(operands[0]);
        var second = Scalar(operands[1]);
        RequireSameKind(first, second);
        long flags = ParseImm(operands[2]);
        if (flags is < 0 or > 15) throw new AsmException($"nzcv {flags} must be 0..15");
        uint signal = mnemonic == "fccmpe" ? 0x10u : 0;
        return 0x1E200400u | ScalarType(first) << 22 | second.Num << 16 | ConditionCode(operands[3]) << 12 | first.Num << 5 | (uint)flags | signal;
    }

    private static uint FloatConditionalSelect(List<string> operands)
    {
        RequireOperands("fcsel", operands, 4);
        var destination = Scalar(operands[0]);
        var first = Scalar(operands[1]);
        var second = Scalar(operands[2]);
        RequireSameKind(destination, first, second);
        return 0x1E200C00u | ScalarType(destination) << 22 | second.Num << 16 | ConditionCode(operands[3]) << 12 | first.Num << 5 | destination.Num;
    }

    private static uint FloatToInteger(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 2);
        var destination = Reg(operands[0]);
        if (destination.IsSp) throw new AsmException($"{mnemonic} cannot write sp");
        var source = Scalar(operands[1]);
        var (rounding, opcode) = mnemonic switch
        {
            "fcvtns" => (0u, 0u),
            "fcvtnu" => (0u, 1u),
            "fcvtms" => (2u, 0u),
            "fcvtmu" => (2u, 1u),
            "fcvtps" => (1u, 0u),
            "fcvtpu" => (1u, 1u),
            "fcvtzs" => (3u, 0u),
            "fcvtzu" => (3u, 1u),
            "fcvtas" => (0u, 4u),
            _ => (0u, 5u),
        };
        return (destination.Wide ? 0x80000000u : 0) | 0x1E200000u | ScalarType(source) << 22 | rounding << 19 | opcode << 16 | source.Num << 5 | destination.Num;
    }

    private static uint IntegerToFloat(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 2);
        var destination = Scalar(operands[0]);
        var source = Reg(operands[1]);
        if (source.IsSp) throw new AsmException($"{mnemonic} cannot read sp");
        uint opcode = mnemonic == "scvtf" ? 2u : 3u;
        return (source.Wide ? 0x80000000u : 0) | 0x1E200000u | ScalarType(destination) << 22 | opcode << 16 | source.Num << 5 | destination.Num;
    }

    private static uint FloatMultiplyAdd(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 4);
        var destination = Scalar(operands[0]);
        var first = Scalar(operands[1]);
        var second = Scalar(operands[2]);
        var addend = Scalar(operands[3]);
        RequireSameKind(destination, first, second, addend);
        uint negate = mnemonic is "fnmadd" or "fnmsub" ? 1u << 21 : 0;
        uint subtract = mnemonic is "fmsub" or "fnmsub" ? 1u << 15 : 0;
        return 0x1F000000u | ScalarType(destination) << 22 | negate | second.Num << 16 | subtract | addend.Num << 10 | first.Num << 5 | destination.Num;
    }
}
