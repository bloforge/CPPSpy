using System.Globalization;

namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static uint? SimdEncoding(string mnemonic, List<string> operands)
    {
        switch (mnemonic)
        {
            case "movi" or "mvni": return VectorMoveImmediate(mnemonic, operands);
            case "dup": return VectorDuplicate(operands);
            case "ins": return VectorInsert(operands);
            case "faddp": return VectorPairwiseAdd(operands);
            case "umov": return VectorToGeneral(operands);
            case "uaddlv": return VectorAddAcrossLanes(operands);
            case "ld1" or "st1": return VectorStructure(mnemonic, operands);
            case "scvtf" or "ucvtf" when operands.Count == 2 && IsFpRegister(operands[0]) && IsFpRegister(operands[1]): return ScalarFpConvert(mnemonic, operands);
            case "mov" when operands.Count == 2 && IsVectorOperand(operands[0]): return VectorMove(operands);
            case "mov" when operands.Count == 2 && operands.Any(IsVectorOperand) && IsVectorOperand(operands[1]) && !IsVectorOperand(operands[0]):
                return IsGeneralOperand(operands[0]) ? VectorToGeneral(operands) : ScalarDuplicate(operands);
        }
        if (!operands.Any(IsVectorOperand)) return null;
        return VectorEncoding(mnemonic, operands);
    }

    private static bool IsGeneralOperand(string text)
    {
        string value = text.Trim().ToLowerInvariant();
        return value.Length > 1 && value[0] is 'x' or 'w';
    }

    private static bool IsVectorOperand(string text)
    {
        string value = text.Trim().ToLowerInvariant();
        return value.Length > 1 && value[0] == 'v' && char.IsDigit(value[1]);
    }

    private static (uint Num, string Suffix) VectorOperand(string text)
    {
        string value = text.Trim().ToLowerInvariant();
        int dot = value.IndexOf('.');
        if (value.Length < 2 || value[0] != 'v' || dot < 2 || !uint.TryParse(value.AsSpan(1, dot - 1), NumberStyles.None, CultureInfo.InvariantCulture, out uint number) || number > 31)
            throw new AsmException($"expected a vector register such as v0.16b or v0.s[1], got '{text}'");
        return (number, value[(dot + 1)..]);
    }

    private static uint Arrangement(string suffix, out uint quad, out uint size)
    {
        quad = suffix switch { "8b" or "4h" or "2s" or "1d" => 0u, "16b" or "8h" or "4s" or "2d" => 1u, _ => throw new AsmException($"unsupported arrangement '.{suffix}'; use 8b, 16b, 4h, 8h, 2s, 4s, 1d or 2d") };
        size = suffix[^1] switch { 'b' => 0u, 'h' => 1u, 's' => 2u, _ => 3u };
        return quad;
    }

    private static (uint Num, uint Size, uint Index) ElementOperand(string text)
    {
        var (number, suffix) = VectorOperand(text);
        int open = suffix.IndexOf('[');
        if (open != 1 || !suffix.EndsWith(']')) throw new AsmException($"expected an element such as v1.s[0], got '{text}'");
        uint size = suffix[0] switch { 'b' => 0u, 'h' => 1u, 's' => 2u, 'd' => 3u, _ => throw new AsmException($"unknown element size in '{text}'") };
        long index = ParseImm(suffix[2..^1]);
        if (index < 0 || index > (16 >> (int)size) - 1) throw new AsmException($"element index {index} must be 0..{(16 >> (int)size) - 1} for .{suffix[0]}");
        return (number, size, (uint)index);
    }

    private static uint VectorMove(List<string> operands)
    {
        RequireOperands("mov", operands, 2);
        var destination = VectorOperand(operands[0]);
        var source = VectorOperand(operands[1]);
        if (destination.Suffix != source.Suffix) throw new AsmException("mov needs both vectors with the same arrangement");
        uint quad = Arrangement(destination.Suffix, out _, out _);
        if (destination.Suffix is not ("8b" or "16b")) throw new AsmException("mov between vectors takes .8b or .16b");
        return 0x0EA01C00u | quad << 30 | source.Num << 16 | source.Num << 5 | destination.Num;
    }

    private static uint VectorMoveImmediate(string mnemonic, List<string> operands)
    {
        if (operands.Count is < 2 or > 3) throw new AsmException($"{mnemonic} takes a register, an immediate and an optional shift");
        bool inverted = mnemonic == "mvni";
        uint quad, number;
        string suffix;
        if (!IsVectorOperand(operands[0]))
        {
            var scalar = Scalar(operands[0]);
            if (inverted || scalar.Kind != 'd') throw new AsmException($"{mnemonic} takes a vector register such as v0.16b, got {operands[0]}");
            (suffix, quad, number) = ("1d", 0u, scalar.Num);
        }
        else
        {
            var destination = VectorOperand(operands[0]);
            suffix = destination.Suffix;
            quad = Arrangement(suffix, out _, out _);
            number = destination.Num;
        }
        long value = ParseImm(operands[1]);
        string shiftName = "lsl";
        long shift = 0;
        if (operands.Count == 3)
        {
            string text = operands[2].Trim().ToLowerInvariant();
            shiftName = new string(text.TakeWhile(char.IsLetter).ToArray());
            if (shiftName is not ("lsl" or "msl")) throw new AsmException($"{mnemonic} takes lsl or msl, got {operands[2]}");
            shift = ParseImm(text[shiftName.Length..]);
        }
        bool msl = shiftName == "msl";
        uint op, cmode;
        uint imm8;
        switch (suffix)
        {
            case "2d" or "1d":
                if (inverted || shift != 0) throw new AsmException($"{mnemonic} .{suffix} takes no shift");
                imm8 = ByteMask((ulong)value);
                op = 1;
                cmode = 0xEu;
                break;
            case "2s" or "4s":
                if (msl)
                {
                    if (shift is not (8 or 16)) throw new AsmException("msl takes #8 or #16");
                    cmode = 0xCu | (shift == 16 ? 1u : 0u);
                }
                else
                {
                    if (shift is not (0 or 8 or 16 or 24)) throw new AsmException($"{mnemonic} .{suffix} takes lsl #0, #8, #16 or #24");
                    cmode = (uint)shift / 8 << 1;
                }
                if (value is < 0 or > 0xFF) throw new AsmException($"{mnemonic} immediate {value} must be 0..255");
                imm8 = (uint)value;
                op = inverted ? 1u : 0u;
                break;
            case "4h" or "8h":
                if (msl || shift is not (0 or 8)) throw new AsmException($"{mnemonic} .{suffix} takes lsl #0 or #8");
                if (value is < 0 or > 0xFF) throw new AsmException($"{mnemonic} immediate {value} must be 0..255");
                imm8 = (uint)value;
                cmode = 0x8u | (uint)shift / 8 << 1;
                op = inverted ? 1u : 0u;
                break;
            default:
                if (inverted || shift != 0 || msl) throw new AsmException($"{mnemonic} .{suffix} takes no shift");
                if (value is < 0 or > 0xFF) throw new AsmException($"{mnemonic} immediate {value} must be 0..255");
                imm8 = (uint)value;
                cmode = 0xEu;
                op = 0;
                break;
        }
        return 0x0F000400u | quad << 30 | op << 29 | (imm8 >> 5) << 16 | cmode << 12 | (imm8 & 0x1F) << 5 | number;
    }

    private static uint ByteMask(ulong bits)
    {
        uint mask = 0;
        for (int i = 0; i < 8; i++)
        {
            ulong part = (bits >> (i * 8)) & 0xFF;
            if (part == 0xFF) mask |= 1u << i;
            else if (part != 0) throw new AsmException($"movi .2d needs each byte to be 00 or ff, got 0x{bits:x16}");
        }
        return mask;
    }

    private static uint VectorDuplicate(List<string> operands)
    {
        RequireOperands("dup", operands, 2);
        var destination = VectorOperand(operands[0]);
        uint quad = Arrangement(destination.Suffix, out _, out uint size);
        if (IsVectorOperand(operands[1]))
        {
            var element = ElementOperand(operands[1]);
            if (element.Size != size) throw new AsmException("dup needs an element with the same size as the destination");
            return 0x0E000400u | quad << 30 | ((element.Index << (int)(size + 1)) | (1u << (int)size)) << 16 | element.Num << 5 | destination.Num;
        }
        var source = Reg(operands[1]);
        if (source.IsSp) throw new AsmException("dup cannot read sp");
        if (source.Wide != (size == 3)) throw new AsmException($"dup .{destination.Suffix} needs {(size == 3 ? "an x" : "a w")} register");
        if (size == 3 && quad == 0) throw new AsmException("dup .1d is not supported; use fmov or ins");
        return 0x0E000C00u | quad << 30 | (1u << (int)size) << 16 | source.Num << 5 | destination.Num;
    }

    private static uint VectorInsert(List<string> operands)
    {
        RequireOperands("ins", operands, 2);
        var destination = ElementOperand(operands[0]);
        if (IsVectorOperand(operands[1]))
        {
            var source = ElementOperand(operands[1]);
            if (source.Size != destination.Size) throw new AsmException("ins needs elements of the same size");
            uint imm5 = (destination.Index << (int)(destination.Size + 1)) | (1u << (int)destination.Size);
            return 0x6E000400u | imm5 << 16 | (source.Index << (int)destination.Size) << 11 | source.Num << 5 | destination.Num;
        }
        var general = Reg(operands[1]);
        if (general.IsSp) throw new AsmException("ins cannot read sp");
        if (general.Wide != (destination.Size == 3)) throw new AsmException($"ins into a .{"bhsd"[(int)destination.Size]} element needs {(destination.Size == 3 ? "an x" : "a w")} register");
        uint general5 = (destination.Index << (int)(destination.Size + 1)) | (1u << (int)destination.Size);
        return 0x4E001C00u | general5 << 16 | general.Num << 5 | destination.Num;
    }

    private static uint VectorPairwiseAdd(List<string> operands)
    {
        if (operands.Count != 2 && operands.Count != 3) throw new AsmException("faddp takes two or three operands");
        if (operands.Count == 2)
        {
            var scalar = Scalar(operands[0]);
            var source = VectorOperand(operands[1]);
            uint scalarSize = scalar.Kind == 'd' ? 1u : 0u;
            if (source.Suffix != (scalar.Kind == 'd' ? "2d" : "2s")) throw new AsmException($"faddp {scalar.Kind}-register needs a .{(scalar.Kind == 'd' ? "2d" : "2s")} source");
            return 0x7E30D800u | scalarSize << 22 | source.Num << 5 | scalar.Num;
        }
        var destination = VectorOperand(operands[0]);
        var first = VectorOperand(operands[1]);
        var second = VectorOperand(operands[2]);
        if (destination.Suffix != first.Suffix || destination.Suffix != second.Suffix) throw new AsmException("faddp needs three vectors with the same arrangement");
        uint quad = Arrangement(destination.Suffix, out _, out uint size);
        uint sizeBit = destination.Suffix switch { "2s" or "4s" => 0u, "2d" => 1u, _ => throw new AsmException($"faddp takes .2s, .4s or .2d, got .{destination.Suffix}") };
        return 0x2E20D400u | quad << 30 | sizeBit << 22 | second.Num << 16 | first.Num << 5 | destination.Num;
    }
}
