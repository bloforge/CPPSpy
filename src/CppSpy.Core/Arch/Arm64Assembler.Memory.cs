using System.Globalization;

namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private sealed record Address(Register Base, long Offset, Register? Index, uint Option, long Amount, bool HasAmount);

    private readonly record struct FpRegister(uint Num, char Kind);

    private readonly record struct Access(uint Size, uint Vector, uint Opc, int Scale, uint? Literal);

    private static uint LoadStore(string mnemonic, List<string> operands, ulong programCounter)
    {
        string access = mnemonic.Replace("ur", "r", StringComparison.Ordinal);
        bool unscaled = access != mnemonic;
        Access shape;
        uint transfer;
        if (IsFpRegister(operands[0]))
        {
            if (access is not ("ldr" or "str")) throw new AsmException($"{mnemonic} takes a general register, got {operands[0]}");
            var fp = FpReg(operands[0]);
            shape = FpAccessOf(access, fp.Kind);
            transfer = fp.Num;
        }
        else
        {
            var gp = Reg(operands[0]);
            if (gp.IsSp) throw new AsmException($"{mnemonic} cannot transfer sp");
            shape = GeneralAccessOf(access, gp, mnemonic, operands[0]);
            transfer = gp.Num;
        }

        if (operands.Count == 2 && IsImm(operands[1]))
        {
            if (shape.Literal is not { } literal) throw new AsmException($"{mnemonic} has no literal form; use {access} with an address such as [x1]");
            return 0x18000000u | literal << 30 | shape.Vector << 26 | Offset(operands[1], programCounter, 19, 5) | transfer;
        }

        if (operands.Count > 3) throw new AsmException($"{mnemonic} takes a register, an address and an optional post-index offset");
        uint core = shape.Size << 30 | 0x38000000u | shape.Vector << 26 | shape.Opc << 22;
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

        if ((preIndex || postIndex) && !address.Base.IsSp && address.Base.Num == transfer)
            throw new AsmException($"base register x{address.Base.Num} cannot also be the transfer register with pre- or post-index");
        if (address.Index is { } index)
        {
            if (unscaled || preIndex || postIndex) throw new AsmException($"{mnemonic} takes an immediate offset, not a register");
            uint shiftBit = ScaledShift(address, shape.Scale);
            return core | 0x00200000u | index.Num << 16 | address.Option << 13 | shiftBit << 12 | 0x800u | address.Base.Num << 5 | transfer;
        }

        if (unscaled || preIndex || postIndex)
        {
            if (address.Offset is < -256 or > 255) throw new AsmException($"offset {address.Offset} must be -256..255");
            uint index9 = postIndex ? 0x400u : preIndex ? 0xC00u : 0u;
            return core | (uint)(address.Offset & 0x1FF) << 12 | index9 | address.Base.Num << 5 | transfer;
        }
        if (address.Offset < 0) throw new AsmException($"offset {address.Offset} is negative; use {access.Insert(2, "u")} for a negative offset");
        if (address.Offset % shape.Scale != 0 || address.Offset / shape.Scale > 0xFFF) throw new AsmException($"offset {address.Offset} must be a multiple of {shape.Scale} from 0 to {0xFFF * shape.Scale}");
        return core | 0x01000000u | (uint)(address.Offset / shape.Scale) << 10 | address.Base.Num << 5 | transfer;
    }

    private static Access GeneralAccessOf(string access, Register transfer, string mnemonic, string registerText)
    {
        uint load = access.StartsWith("ld", StringComparison.Ordinal) ? 1u : 0u;
        switch (access)
        {
            case "ldr" or "str":
                return transfer.Wide
                    ? new Access(3, 0, load, 8, load == 1 ? 1u : null)
                    : new Access(2, 0, load, 4, load == 1 ? 0u : null);
            case "ldrb" or "strb" or "ldrh" or "strh":
                if (transfer.Wide) throw new AsmException($"{mnemonic} takes a w register, got {registerText}");
                return access.EndsWith('b') ? new Access(0, 0, load, 1, null) : new Access(1, 0, load, 2, null);
            case "ldrsw":
                if (!transfer.Wide) throw new AsmException($"{mnemonic} takes an x register, got {registerText}");
                return new Access(2, 0, 2, 4, 2);
            case "ldrsb" or "ldrsh":
                uint signedOpc = transfer.Wide ? 2u : 3u;
                return access == "ldrsb" ? new Access(0, 0, signedOpc, 1, null) : new Access(1, 0, signedOpc, 2, null);
            default:
                throw new AsmException($"unsupported instruction '{mnemonic}'");
        }
    }

    private static Access FpAccessOf(string access, char kind)
    {
        uint load = access == "ldr" ? 1u : 0u;
        return kind switch
        {
            'b' => new Access(0, 1, load, 1, null),
            'h' => new Access(1, 1, load, 2, null),
            's' => new Access(2, 1, load, 4, 0),
            'd' => new Access(3, 1, load, 8, 1),
            _ => new Access(0, 1, load == 1 ? 3u : 2u, 16, 2),
        };
    }

    private static uint ScaledShift(Address address, int scale)
    {
        if (!address.HasAmount) return 0;
        int log2 = scale switch { 1 => 0, 2 => 1, 4 => 2, 8 => 3, _ => 4 };
        if (address.Amount == log2) return 1;
        if (address.Amount == 0) return 0;
        throw new AsmException($"shift #{address.Amount} must be {(log2 == 0 ? "#0" : $"#0 or #{log2}")} for this access");
    }

    private static uint LoadStorePair(string mnemonic, List<string> operands, string? postIndexImmediate)
    {
        bool load = mnemonic is "ldp" or "ldpsw";
        bool vector = IsFpRegister(operands[0]);
        uint opc;
        int scale;
        uint transfer, second;
        if (vector)
        {
            if (mnemonic == "ldpsw") throw new AsmException("ldpsw takes two x registers");
            if (!IsFpRegister(operands[1]) || FpReg(operands[0]).Kind != FpReg(operands[1]).Kind)
                throw new AsmException($"{mnemonic} needs two registers of the same size, got {operands[0]}, {operands[1]}");
            var fp = FpReg(operands[0]);
            (opc, scale) = fp.Kind switch
            {
                's' => (0u, 4),
                'd' => (1u, 8),
                'q' => (2u, 16),
                _ => throw new AsmException($"{mnemonic} takes s, d or q registers, got {operands[0]}"),
            };
            transfer = fp.Num;
            second = FpReg(operands[1]).Num;
        }
        else
        {
            var first = Reg(operands[0]);
            var other = Reg(operands[1]);
            if (first.Wide != other.Wide) throw new AsmException($"register widths differ: {operands[0]}, {operands[1]}");
            if (first.IsSp || other.IsSp) throw new AsmException($"{mnemonic} cannot transfer sp");
            if (mnemonic == "ldpsw" && !first.Wide) throw new AsmException("ldpsw takes two x registers");
            opc = mnemonic == "ldpsw" ? 1u : first.Wide ? 2u : 0u;
            scale = first.Wide && mnemonic != "ldpsw" ? 8 : 4;
            transfer = first.Num;
            second = other.Num;
        }

        bool pre = operands[2].EndsWith('!');
        if (postIndexImmediate is not null && operands[2].Contains(',')) throw new AsmException("post-index needs a base register alone, such as [sp], #16");
        var address = ParseAddress(operands[2].TrimEnd('!'));
        if (address.Index is not null) throw new AsmException($"{mnemonic} takes an immediate offset, not a register");
        if (load && transfer == second) throw new AsmException($"{mnemonic} cannot load the same register twice");
        if ((pre || postIndexImmediate is not null) && !address.Base.IsSp && (address.Base.Num == transfer || address.Base.Num == second))
            throw new AsmException($"base register x{address.Base.Num} cannot also be transferred with pre- or post-index");
        long offset = postIndexImmediate is not null ? ParseImm(postIndexImmediate) : address.Offset;
        if (offset % scale != 0 || offset / scale < -64 || offset / scale > 63) throw new AsmException($"offset {offset} must be a multiple of {scale} from {-64 * scale} to {63 * scale}");
        uint mode = postIndexImmediate is not null ? 0x00800000u : pre ? 0x01800000u : 0x01000000u;
        return opc << 30 | 0x28000000u | (vector ? 0x04000000u : 0) | mode | (load ? 0x00400000u : 0) | ((uint)(offset / scale) & 0x7F) << 15 | second << 10 | address.Base.Num << 5 | transfer;
    }

    private static bool IsFpRegister(string text)
    {
        string value = text.Trim().ToLowerInvariant();
        return value.Length >= 2 && (value[0] is 'b' or 'h' or 's' or 'd' or 'q') && uint.TryParse(value.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out uint number) && number <= 31;
    }

    private static FpRegister FpReg(string text)
    {
        string value = text.Trim().ToLowerInvariant();
        if (!IsFpRegister(value)) throw new AsmException($"expected a scalar fp or simd register, got '{text}'");
        return new FpRegister(uint.Parse(value.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture), value[0]);
    }

    private static Address ParseAddress(string text)
    {
        text = text.Trim();
        if (!text.StartsWith('[') || !text.EndsWith(']')) throw new AsmException($"expected an address such as [x1, #8], got '{text}'");
        var parts = text[1..^1].Split(',', StringSplitOptions.TrimEntries);
        var baseRegister = Reg(parts[0]);
        if (!baseRegister.Wide) throw new AsmException($"base register {parts[0]} must be x or sp");
        StackRegister(baseRegister);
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
