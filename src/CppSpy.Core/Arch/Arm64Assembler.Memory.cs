namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private sealed record Address(Register Base, long Offset, Register? Index, uint Option, long Amount, bool HasAmount);

    private static uint LoadStore(string mnemonic, List<string> operands, ulong programCounter)
    {
        string access = mnemonic.Replace("ur", "r", StringComparison.Ordinal);
        bool unscaled = access != mnemonic;
        var transfer = Reg(operands[0]);
        if (transfer.IsSp) throw new AsmException($"{mnemonic} cannot transfer sp");
        if (operands.Count == 2 && IsImm(operands[1])) return LiteralLoad(mnemonic, transfer, operands[1], programCounter);
        if (operands.Count > 3) throw new AsmException($"{mnemonic} takes a register, an address and an optional post-index offset");
        var (size, vector, opc, scale) = AccessOf(access, transfer, mnemonic, operands[0]);
        uint core = size << 30 | 0x38000000u | vector << 26 | opc << 22;

        bool postIndex = operands.Count == 3;
        string memory = operands[1].Trim();
        bool preIndex = memory.EndsWith('!');
        if (preIndex) memory = memory[..^1].TrimEnd();
        if (postIndex && (preIndex || memory.Contains(',')))
            throw new AsmException("post-index needs a base register alone, such as [x1], #8");
        if ((preIndex || postIndex) && unscaled) throw new AsmException($"{mnemonic} has no pre-index or post-index form; use {access}");
        var address = ParseAddress(memory);
        if (postIndex)
        {
            if (!IsImm(operands[2])) throw new AsmException($"post-index offset {operands[2]} must be an immediate, such as #8");
            address = address with { Offset = ParseImm(operands[2]) };
        }

        if (address.Index is { } index)
        {
            if (unscaled || preIndex || postIndex) throw new AsmException($"{mnemonic} takes an immediate offset, not a register");
            uint shiftBit = ScaledShift(address, scale);
            return core | 0x00200000u | index.Num << 16 | address.Option << 13 | shiftBit << 12 | 0x800u | address.Base.Num << 5 | transfer.Num;
        }

        if (unscaled || preIndex || postIndex)
        {
            if (address.Offset is < -256 or > 255) throw new AsmException($"offset {address.Offset} must be -256..255");
            uint index9 = postIndex ? 0x400u : preIndex ? 0xC00u : 0u;
            return core | (uint)(address.Offset & 0x1FF) << 12 | index9 | address.Base.Num << 5 | transfer.Num;
        }
        if (address.Offset < 0) throw new AsmException($"offset {address.Offset} is negative; use {access.Insert(2, "u")} for a negative offset");
        if (address.Offset % scale != 0 || address.Offset / scale > 0xFFF) throw new AsmException($"offset {address.Offset} must be a multiple of {scale} from 0 to {0xFFF * scale}");
        return core | 0x01000000u | (uint)(address.Offset / scale) << 10 | address.Base.Num << 5 | transfer.Num;
    }

    private static (uint Size, uint Vector, uint Opc, int Scale) AccessOf(string access, Register transfer, string mnemonic, string registerText)
    {
        uint load = access.StartsWith("ld", StringComparison.Ordinal) ? 1u : 0u;
        switch (access)
        {
            case "ldr" or "str":
                return transfer.Wide ? (3u, 0u, load, 8) : (2u, 0u, load, 4);
            case "ldrb" or "strb" or "ldrh" or "strh":
                if (transfer.Wide) throw new AsmException($"{mnemonic} takes a w register, got {registerText}");
                return access.EndsWith('b') ? (0u, 0u, load, 1) : (1u, 0u, load, 2);
            case "ldrsw":
                if (!transfer.Wide) throw new AsmException($"{mnemonic} takes an x register, got {registerText}");
                return (2u, 0u, 2u, 4);
            case "ldrsb" or "ldrsh":
                uint signedOpc = transfer.Wide ? 2u : 3u;
                return access == "ldrsb" ? (0u, 0u, signedOpc, 1) : (1u, 0u, signedOpc, 2);
            default:
                throw new AsmException($"unsupported instruction '{mnemonic}'");
        }
    }

    private static uint LiteralLoad(string mnemonic, Register transfer, string target, ulong programCounter)
    {
        if (mnemonic is not ("ldr" or "ldrsw")) throw new AsmException($"{mnemonic} has no literal form; use ldr with a label or #address");
        if (mnemonic == "ldrsw" && !transfer.Wide) throw new AsmException("ldrsw takes an x register, got a w register");
        uint opcode = mnemonic == "ldrsw" ? 0x98000000u : transfer.Wide ? 0x58000000u : 0x18000000u;
        return opcode | Offset(target, programCounter, 19, 5) | transfer.Num;
    }

    private static uint ScaledShift(Address address, int scale)
    {
        if (!address.HasAmount) return 0;
        int log2 = scale switch { 1 => 0, 2 => 1, 4 => 2, _ => 3 };
        if (address.Amount == log2) return 1;
        if (address.Amount == 0) return 0;
        throw new AsmException($"shift #{address.Amount} must be {(log2 == 0 ? "#0" : $"#0 or #{log2}")} for this access");
    }

    private static Address ParseAddress(string text)
    {
        text = text.Trim();
        if (!text.StartsWith('[') || !text.EndsWith(']')) throw new AsmException($"expected an address such as [x1, #8], got '{text}'");
        var parts = text[1..^1].Split(',', StringSplitOptions.TrimEntries);
        var baseRegister = Reg(parts[0]);
        if (!baseRegister.Wide) throw new AsmException($"base register {parts[0]} must be x or sp");
        if (parts.Length == 1) return new Address(baseRegister, 0, null, 0, 0, false);
        if (parts.Length == 2 && IsImm(parts[1])) return new Address(baseRegister, ParseImm(parts[1]), null, 0, 0, false);
        if (parts.Length == 2)
        {
            var plainIndex = Reg(parts[1]);
            if (!plainIndex.Wide || plainIndex.IsSp) throw new AsmException($"index register {parts[1]} must be an x register; a w register needs uxtw or sxtw");
            return new Address(baseRegister, 0, plainIndex, 0b011, 0, false);
        }
        if (parts.Length != 3) throw new AsmException($"expected [base], [base, #offset] or [base, index, extend], got '{text}'");
        var index = Reg(parts[1]);
        if (index.IsSp) throw new AsmException("index register cannot be sp");
        string extend = parts[2].ToLowerInvariant();
        string name = new string(extend.TakeWhile(char.IsLetter).ToArray());
        string rest = extend[name.Length..].Trim();
        uint option = name switch
        {
            "uxtw" => 0b010u,
            "lsl" or "uxtx" => 0b011u,
            "sxtw" => 0b110u,
            "sxtx" => 0b111u,
            _ => throw new AsmException($"unsupported extend '{parts[2]}'; use lsl, uxtw, sxtw or sxtx"),
        };
        bool wantsWide = option is 0b011u or 0b111u;
        if (index.Wide != wantsWide) throw new AsmException($"{name} needs {(wantsWide ? "an x" : "a w")} index register, got {parts[1]}");
        if (rest.Length == 0) return new Address(baseRegister, 0, index, option, 0, false);
        return new Address(baseRegister, 0, index, option, ParseImm(rest), true);
    }
}
