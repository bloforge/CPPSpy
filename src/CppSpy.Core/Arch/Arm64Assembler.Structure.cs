namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static uint VectorStructure(string mnemonic, List<string> operands)
    {
        if (operands.Count is < 2 or > 3) throw new AsmException($"{mnemonic} takes a register list, an address and an optional post-index");
        string list = operands[0].Trim();
        if (!list.StartsWith('{') || !list.EndsWith('}')) throw new AsmException($"{mnemonic} needs a register list in braces, such as {{v0.16b}}");
        var registers = list[1..^1].Split(',').Select(text => VectorOperand(text)).ToList();
        if (registers.Count is < 1 or > 4) throw new AsmException($"{mnemonic} takes one to four registers, got {registers.Count}");
        string suffix = registers[0].Suffix;
        uint quad = Arrangement(suffix, out _, out uint size);
        for (int i = 0; i < registers.Count; i++)
        {
            if (registers[i].Suffix != suffix) throw new AsmException($"{mnemonic} needs registers with the same arrangement");
            if (registers[i].Num != (registers[0].Num + i) % 32) throw new AsmException($"{mnemonic} needs consecutive registers");
        }
        string address = operands[1].Trim();
        if (!address.StartsWith('[') || !address.EndsWith(']')) throw new AsmException($"{mnemonic} needs an address such as [x0]");
        var baseRegister = Reg(address[1..^1]);
        if (!baseRegister.Wide) throw new AsmException($"{mnemonic} needs an x register as its address");
        uint opcode = registers.Count switch { 1 => 0b0111u, 2 => 0b1010u, 3 => 0b0110u, _ => 0b0010u };
        uint load = mnemonic == "ld1" ? 0x00400000u : 0;
        uint transfer = quad << 30 | opcode << 12 | size << 10 | baseRegister.Num << 5 | registers[0].Num;
        if (operands.Count == 2) return 0x0C000000u | load | transfer;
        uint bytes = (uint)registers.Count * (quad == 1 ? 16u : 8u);
        if (ParseImm(operands[2]) != bytes) throw new AsmException($"post-index must be #{bytes} for {registers.Count} register(s) of .{suffix}, got {operands[2]}");
        return 0x0C9F0000u | load | transfer;
    }
}
