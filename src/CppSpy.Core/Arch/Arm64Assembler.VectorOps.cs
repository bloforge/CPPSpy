namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static uint VectorIntegerCompare(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 3);
        var destination = VectorOperand(operands[0]);
        var first = VectorOperand(operands[1]);
        var second = VectorOperand(operands[2]);
        RequireArrangement(mnemonic, destination.Suffix, first.Suffix, second.Suffix);
        uint quad = Arrangement(destination.Suffix, out _, out uint size);
        var (unsigned, opcode) = mnemonic switch
        {
            "cmgt" => (0u, 0b00110u),
            "cmge" => (0u, 0b00111u),
            "cmhi" => (1u, 0b00110u),
            "cmhs" => (1u, 0b00111u),
            "cmeq" => (1u, 0b10001u),
            "cmtst" => (0u, 0b10001u),
            "sshl" => (0u, 0b01000u),
            _ => (1u, 0b01000u),
        };
        return 0x0E200400u | quad << 30 | unsigned << 29 | size << 22 | second.Num << 16 | opcode << 11 | first.Num << 5 | destination.Num;
    }

    private static uint VectorCompareZero(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 3);
        if (!IsImm(operands[2]) || ParseImm(operands[2]) != 0) throw new AsmException($"{mnemonic} compares with #0 only");
        var destination = VectorOperand(operands[0]);
        var source = VectorOperand(operands[1]);
        RequireArrangement(mnemonic, destination.Suffix, source.Suffix);
        uint quad = Arrangement(destination.Suffix, out _, out uint size);
        var (unsigned, opcode) = mnemonic switch
        {
            "cmgt" => (0u, 0b01000u),
            "cmeq" => (0u, 0b01001u),
            "cmlt" => (0u, 0b01010u),
            "cmge" => (1u, 0b01000u),
            _ => (1u, 0b01001u),
        };
        return 0x0E200800u | quad << 30 | unsigned << 29 | size << 22 | opcode << 12 | source.Num << 5 | destination.Num;
    }

    private static uint VectorShiftImmediate(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 3);
        var destination = VectorOperand(operands[0]);
        var source = VectorOperand(operands[1]);
        RequireArrangement(mnemonic, destination.Suffix, source.Suffix);
        uint quad = Arrangement(destination.Suffix, out _, out uint size);
        long shift = ParseImm(operands[2]);
        int elementBits = 8 << (int)size;
        bool left = mnemonic == "shl";
        if (left ? shift < 0 || shift >= elementBits : shift < 1 || shift > elementBits)
            throw new AsmException($"{mnemonic} .{destination.Suffix} takes a shift of {(left ? $"0..{elementBits - 1}" : $"1..{elementBits}")}, got {shift}");
        uint encoded = (uint)(left ? elementBits + shift : 2 * elementBits - shift);
        uint opcode = mnemonic switch { "shl" => 0x0F005400u, "sshr" => 0x0F000400u, _ => 0x2F000400u };
        return opcode | quad << 30 | encoded << 16 | source.Num << 5 | destination.Num;
    }

    private static uint VectorReverseOrCount(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 2);
        var destination = VectorOperand(operands[0]);
        var source = VectorOperand(operands[1]);
        RequireArrangement(mnemonic, destination.Suffix, source.Suffix);
        uint quad = Arrangement(destination.Suffix, out _, out uint size);
        if (mnemonic == "cnt")
        {
            if (size != 0) throw new AsmException($"cnt takes .8b or .16b, got .{destination.Suffix}");
            return 0x0E205800u | quad << 30 | source.Num << 5 | destination.Num;
        }
        if (size == 3) throw new AsmException($"rev64 takes .8b to .4s, got .{destination.Suffix}");
        return 0x0E200800u | quad << 30 | size << 22 | source.Num << 5 | destination.Num;
    }

    private static uint VectorAddAcrossLanes(List<string> operands)
    {
        RequireOperands("uaddlv", operands, 2);
        var source = VectorOperand(operands[1]);
        uint quad = Arrangement(source.Suffix, out _, out uint size);
        char kind = size switch
        {
            0 => 'h',
            1 => 's',
            2 => 'd',
            _ => throw new AsmException($"uaddlv takes .8b, .16b, .4h, .8h or .4s, got .{source.Suffix}"),
        };
        var destination = FpReg(operands[0]);
        if (destination.Kind != kind) throw new AsmException($"uaddlv .{source.Suffix} writes a {kind} register, got {operands[0]}");
        return 0x2E303800u | quad << 30 | size << 22 | source.Num << 5 | destination.Num;
    }

    private static uint ScalarFpConvert(string mnemonic, List<string> operands)
    {
        RequireOperands(mnemonic, operands, 2);
        var destination = Scalar(operands[0]);
        var source = Scalar(operands[1]);
        RequireSameKind(destination, source);
        uint opcode = mnemonic == "scvtf" ? 0x5E21D800u : 0x7E21D800u;
        return opcode | ScalarType(destination) << 22 | source.Num << 5 | destination.Num;
    }
}
