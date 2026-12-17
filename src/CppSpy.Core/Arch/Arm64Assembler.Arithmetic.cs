namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static uint AddSub(bool sub, bool setFlags, Register destination, Register first, string second, string? tail)
    {
        if (IsImm(second))
        {
            long value = ParseImm(second);
            if (value < 0) { value = -value; sub = !sub; }
            return AddSubImm(destination, first, value, tail is null ? -1 : ParseShiftAmount(tail, "lsl"), sub, setFlags);
        }
        var source = Reg(second);
        string name = tail is null ? string.Empty : new string(tail.Trim().ToLowerInvariant().TakeWhile(char.IsLetter).ToArray());
        bool hasSp = first.IsSp || destination.IsSp;
        bool extended = name is "uxtb" or "uxth" or "uxtw" or "uxtx" or "sxtb" or "sxth" or "sxtw" or "sxtx" || (hasSp && name is "" or "lsl");
        if (!extended)
        {
            if (hasSp || source.IsSp) throw new AsmException("sp needs an extend such as uxtx, not a shift");
            return AddSubReg(destination, first, source, tail, sub, setFlags);
        }
        return AddSubExtended(sub, setFlags, destination, first, source, name, tail);
    }

    private static uint AddSubImm(Register destination, Register source, long immediateValue, int shift, bool sub, bool setFlags)
    {
        RequireSameWidth(destination, source);
        StackRegister(source);
        if (setFlags) ZeroRegister(destination);
        else StackRegister(destination);
        if (shift < 0)
        {
            if (immediateValue is >= 0 and <= 0xFFF) shift = 0;
            else if (immediateValue % 4096 == 0 && immediateValue / 4096 is >= 0 and <= 0xFFF)
            {
                immediateValue /= 4096;
                shift = 12;
            }
            else throw new AsmException($"immediate {immediateValue} must be 0..4095, or a multiple of 4096 up to 16773120");
        }
        if (shift is not (0 or 12)) throw new AsmException($"shift {shift} must be lsl #0 or lsl #12");
        if (immediateValue is < 0 or > 0xFFF) throw new AsmException($"immediate {immediateValue} must be 0..4095");
        uint opcodeBits = (sub ? 0x40000000u : 0) | (setFlags ? 0x20000000u : 0) | 0x11000000u | (destination.Wide ? 0x80000000u : 0);
        return opcodeBits | (shift == 12 ? 1u << 22 : 0) | (uint)immediateValue << 10 | source.Num << 5 | destination.Num;
    }

    private static uint AddSubReg(Register destination, Register firstSource, Register secondSource, string? shift, bool sub, bool setFlags)
    {
        RequireSameWidth(destination, firstSource, secondSource);
        ZeroRegisters(destination, firstSource, secondSource);
        var (type, amount) = ParseShift(shift, destination.Wide);
        if (type == 3) throw new AsmException("add and sub cannot use ror; use lsl, lsr or asr");
        uint opcodeBits = (sub ? 0x40000000u : 0) | (setFlags ? 0x20000000u : 0) | 0x0B000000u | (destination.Wide ? 0x80000000u : 0);
        return opcodeBits | type << 22 | secondSource.Num << 16 | amount << 10 | firstSource.Num << 5 | destination.Num;
    }

    private static uint AddSubExtended(bool sub, bool setFlags, Register destination, Register first, Register source, string name, string? tail)
    {
        RequireSameWidth(destination, first);
        StackRegister(first);
        if (setFlags) ZeroRegister(destination);
        else StackRegister(destination);
        if (source.IsSp) throw new AsmException("sp cannot be the extended register");
        uint option = name switch
        {
            "" or "lsl" => destination.Wide ? 0b011u : 0b010u,
            "uxtb" => 0b000u,
            "uxth" => 0b001u,
            "uxtw" => 0b010u,
            "uxtx" => 0b011u,
            "sxtb" => 0b100u,
            "sxth" => 0b101u,
            "sxtw" => 0b110u,
            "sxtx" => 0b111u,
            _ => throw new AsmException($"unsupported extend '{name}'; use uxtb, uxth, uxtw, uxtx, sxtb, sxth, sxtw or sxtx"),
        };
        if (!destination.Wide && option is 0b011u or 0b111u) throw new AsmException($"{name} needs x registers; use uxtw or sxtw with w registers");
        bool wideSource = option is 0b011u or 0b111u;
        if (source.Wide != wideSource) throw new AsmException($"{(name == "" ? "lsl" : name)} needs {(wideSource ? "an x" : "a w")} register as its third operand");
        long amount = 0;
        if (tail is not null && tail.Trim().Length > name.Length)
        {
            amount = ParseImm(tail.Trim()[name.Length..]);
            if (amount is < 0 or > 4) throw new AsmException($"extend shift #{amount} must be #0..#4");
        }
        return (destination.Wide ? 0x80000000u : 0) | (sub ? 0x40000000u : 0) | (setFlags ? 0x20000000u : 0) | 0x0B200000u | source.Num << 16 | option << 13 | (uint)amount << 10 | first.Num << 5 | destination.Num;
    }
}
