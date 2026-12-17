using System.Buffers.Binary;
using System.Globalization;

namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static readonly string[] Conditions =
        { "eq", "ne", "cs", "cc", "mi", "pl", "vs", "vc", "hi", "ls", "ge", "lt", "gt", "le", "al", "nv" };

    public static Result<byte[]> Assemble(string text, ulong address)
    {
        var output = new List<byte>();
        foreach (var raw in text.Split(new[] { ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries))
        {
            string line = WithoutComment(raw);
            if (line.Length == 0) continue;
            var encoded = AssembleOne(line, address + (ulong)output.Count);
            if (!encoded.IsOk) return Result<byte[]>.Fail($"'{line}': {encoded.Error}");
            var word = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(word, encoded.Value);
            output.AddRange(word);
        }
        return output.Count == 0 ? Result<byte[]>.Fail("nothing to assemble") : Result<byte[]>.Ok(output.ToArray());
    }

    private static string WithoutComment(string line)
    {
        int comment = line.IndexOf("//", StringComparison.Ordinal);
        return (comment < 0 ? line : line[..comment]).Trim();
    }

    private static Result<uint> AssembleOne(string line, ulong programCounter)
    {
        try { return Result<uint>.Ok(Encode(line, programCounter)); }
        catch (AsmException exception) { return Result<uint>.Fail(exception.Message); }
    }

    private sealed class AsmException(string message) : Exception(message);

    private static uint Encode(string line, ulong programCounter)
    {
        int space = line.IndexOfAny(new[] { ' ', '\t' });
        string mnemonic = (space < 0 ? line : line[..space]).ToLowerInvariant();
        string rest = space < 0 ? "" : line[(space + 1)..].Trim();
        var operands = SplitOperands(rest);

        switch (mnemonic)
        {
            case "nop": return A64.Nop;
            case "ret": return 0xD65F0000 | (operands.Count > 0 ? Reg(operands[0]).Num << 5 : 30u << 5);
            case "br": return 0xD61F0000 | Reg(Need(operands, 1)[0]).Num << 5;
            case "blr": return 0xD63F0000 | Reg(Need(operands, 1)[0]).Num << 5;
            case "svc": return 0xD4000001 | Imm16(Need(operands, 1)[0]) << 5;
            case "brk": return 0xD4200000 | Imm16(Need(operands, 1)[0]) << 5;

            case "b": return 0x14000000 | Offset(Need(operands, 1)[0], programCounter, 26, 0);
            case "bl": return 0x94000000 | Offset(Need(operands, 1)[0], programCounter, 26, 0);
            case var branch when branch.StartsWith("b.", StringComparison.Ordinal):
                {
                    return 0x54000000 | Offset(Need(operands, 1)[0], programCounter, 19, 5) | ConditionCode(branch[2..]);
                }
            case "cbz" or "cbnz":
                {
                    var register = Reg(Need(operands, 2)[0]);
                    uint baseOpcode = mnemonic == "cbz" ? 0x34000000u : 0x35000000u;
                    return baseOpcode | (register.Wide ? 0x80000000u : 0) | Offset(operands[1], programCounter, 19, 5) | register.Num;
                }
            case "tbz" or "tbnz":
                {
                    var testRegister = Reg(Need(operands, 3)[0]);
                    uint bit = (uint)ParseImm(operands[1]);
                    if (bit > 63) throw new AsmException($"bit number {operands[1]} out of range");
                    uint testOpcode = mnemonic == "tbz" ? 0x36000000u : 0x37000000u;
                    return testOpcode | ((bit >> 5) << 31) | ((bit & 0x1F) << 19) | Offset(operands[2], programCounter, 14, 5) | testRegister.Num;
                }

            case "movz" or "movk" or "movn" when operands.Count >= 2 && IsImm(operands[1]):
                {
                    var destination = Reg(operands[0]);
                    long moveImmediate = ParseImm(operands[1]);
                    int shift = operands.Count > 2 ? ParseShiftAmount(operands[2], "lsl") : 0;
                    if (moveImmediate is < 0 or > 0xFFFF) throw new AsmException($"immediate {moveImmediate} must be 0..65535");
                    if (shift % 16 != 0 || shift > (destination.Wide ? 48 : 16)) throw new AsmException($"shift {shift} must be 0, 16{(destination.Wide ? ", 32 or 48" : "")}");
                    uint moveOpcode = mnemonic switch { "movz" => 0x52800000u, "movk" => 0x72800000u, _ => 0x12800000u };
                    return moveOpcode | (destination.Wide ? 0x80000000u : 0) | (uint)(shift / 16) << 21 | (uint)moveImmediate << 5 | destination.Num;
                }
            case "mov" when operands.Count == 2 && IsImm(operands[1]):
                return MovImmediate(Reg(operands[0]), ParseImm(operands[1]));
            case "mov" when operands.Count == 2:
                {
                    var moveDestination = Reg(operands[0]); var moveSource = Reg(operands[1]);
                    if (moveDestination.IsSp || moveSource.IsSp) return AddSubImm(moveDestination, moveSource, 0, 0, sub: false, setFlags: false);
                    return LogicalReg(0x2A000000, moveDestination, new Register(31, moveDestination.Wide, false), moveSource, null);
                }
            case "adrp" or "adr":
                {
                    var addressDestination = Reg(Need(operands, 2)[0]);
                    long target = ParseImm(operands[1]);
                    long delta;
                    if (mnemonic == "adrp") delta = (target >> 12) - ((long)programCounter >> 12);
                    else delta = target - (long)programCounter;
                    if (delta < -(1L << 20) || delta >= (1L << 20)) throw new AsmException($"target {operands[1]} out of range");
                    uint imm21 = (uint)delta & 0x1FFFFF;
                    return (mnemonic == "adrp" ? 0x90000000u : 0x10000000u) | (imm21 & 3) << 29 | (imm21 >> 2) << 5 | addressDestination.Num;
                }

            case "add" or "sub" or "adds" or "subs":
                {
                    bool sub = mnemonic.StartsWith("sub"), flags = mnemonic.EndsWith('s');
                    Need(operands, 3);
                    var arithmeticDestination = Reg(operands[0]); var firstOperand = Reg(operands[1]);
                    if (IsImm(operands[2]))
                    {
                        long arithmeticImmediate = ParseImm(operands[2]);
                        int shift = operands.Count > 3 ? ParseShiftAmount(operands[3], "lsl") : 0;
                        if (arithmeticImmediate < 0) { arithmeticImmediate = -arithmeticImmediate; sub = !sub; }
                        return AddSubImm(arithmeticDestination, firstOperand, arithmeticImmediate, shift, sub, flags);
                    }
                    return AddSubReg(arithmeticDestination, firstOperand, Reg(operands[2]), operands.Count > 3 ? operands[3] : null, sub, flags);
                }
            case "cmp" or "cmn":
                {
                    Need(operands, 2);
                    var comparedRegister = Reg(operands[0]);
                    var zr = new Register(31, comparedRegister.Wide, false);
                    bool sub = mnemonic == "cmp";
                    if (IsImm(operands[1]))
                    {
                        long compareImmediate = ParseImm(operands[1]);
                        if (compareImmediate < 0) { compareImmediate = -compareImmediate; sub = !sub; }
                        return AddSubImm(zr, comparedRegister, compareImmediate, operands.Count > 2 ? ParseShiftAmount(operands[2], "lsl") : 0, sub, true);
                    }
                    return AddSubReg(zr, comparedRegister, Reg(operands[1]), operands.Count > 2 ? operands[2] : null, sub, true);
                }
            case "and" or "orr" or "eor" or "ands":
                {
                    Need(operands, 3);
                    var logicalDestination = Reg(operands[0]); var logicalSource = Reg(operands[1]);
                    uint logicalOpcode = mnemonic switch { "and" => 0x0A000000u, "orr" => 0x2A000000u, "eor" => 0x4A000000u, _ => 0x6A000000u };
                    if (IsImm(operands[2]))
                        return LogicalImmediate(mnemonic, logicalDestination, logicalSource, ParseImm(operands[2]));
                    return LogicalReg(logicalOpcode, logicalDestination, logicalSource, Reg(operands[2]), operands.Count > 3 ? operands[3] : null);
                }

            case "csel" or "csinc" or "csinv" or "csneg":
                {
                    Need(operands, 4);
                    uint selectOpcode = mnemonic switch { "csel" => 0x1A800000u, "csinc" => 0x1A800400u, "csinv" => 0x5A800000u, _ => 0x5A800400u };
                    return ConditionalSelect(selectOpcode, Reg(operands[0]), Reg(operands[1]), Reg(operands[2]), ConditionCode(operands[3]));
                }
            case "cset" or "csetm":
                {
                    Need(operands, 2);
                    var flag = Reg(operands[0]);
                    var zero = new Register(31, flag.Wide, false);
                    uint inverted = ConditionCode(operands[1]) ^ 1u;
                    return ConditionalSelect(mnemonic == "cset" ? 0x1A800400u : 0x5A800000u, flag, zero, zero, inverted);
                }
            case "madd" or "msub":
                {
                    Need(operands, 4);
                    return MultiplyAdd(mnemonic == "madd" ? 0x1B000000u : 0x1B008000u, Reg(operands[0]), Reg(operands[1]), Reg(operands[2]), Reg(operands[3]));
                }
            case "mul":
                {
                    Need(operands, 3);
                    var product = Reg(operands[0]);
                    return MultiplyAdd(0x1B000000u, product, Reg(operands[1]), Reg(operands[2]), new Register(31, product.Wide, false));
                }
            case "udiv" or "sdiv":
                {
                    Need(operands, 3);
                    return DataProcessing2Source(mnemonic == "udiv" ? 0x1AC00800u : 0x1AC00C00u, Reg(operands[0]), Reg(operands[1]), Reg(operands[2]));
                }
            case "lsl" or "lsr" or "asr" when operands.Count == 3 && !IsImm(operands[2]):
                {
                    uint shiftOpcode = mnemonic switch { "lsl" => 0x1AC02000u, "lsr" => 0x1AC02400u, _ => 0x1AC02800u };
                    return DataProcessing2Source(shiftOpcode, Reg(operands[0]), Reg(operands[1]), Reg(operands[2]));
                }
            case "lsl" or "lsr" or "asr" when operands.Count == 3:
                {
                    var shifted = Reg(operands[0]);
                    var source = Reg(operands[1]);
                    RequireSameWidth(shifted, source);
                    int size = shifted.Wide ? 64 : 32;
                    long amount = ParseImm(operands[2]);
                    if (amount < 0 || amount >= size) throw new AsmException($"shift amount {amount} must be 0..{size - 1}");
                    return mnemonic switch
                    {
                        "lsl" => Bitfield(0x53000000u, shifted, source, (uint)((size - amount) % size), (uint)(size - 1 - amount)),
                        "lsr" => Bitfield(0x53000000u, shifted, source, (uint)amount, (uint)(size - 1)),
                        _ => Bitfield(0x13000000u, shifted, source, (uint)amount, (uint)(size - 1)),
                    };
                }
            case "ubfx" or "sbfx":
                {
                    Need(operands, 4);
                    var extracted = Reg(operands[0]);
                    var extractedFrom = Reg(operands[1]);
                    RequireSameWidth(extracted, extractedFrom);
                    int size = extracted.Wide ? 64 : 32;
                    long lsb = ParseImm(operands[2]), width = ParseImm(operands[3]);
                    if (lsb < 0 || width < 1 || lsb + width > size) throw new AsmException($"bit field #{lsb}, #{width} does not fit in {size} bits");
                    return Bitfield(mnemonic == "ubfx" ? 0x53000000u : 0x13000000u, extracted, extractedFrom, (uint)lsb, (uint)(lsb + width - 1));
                }
            case "sxtw":
                {
                    Need(operands, 2);
                    var widened = Reg(operands[0]);
                    var narrow = Reg(operands[1]);
                    if (!widened.Wide || narrow.Wide) throw new AsmException("sxtw takes an x register and a w register");
                    return Bitfield(0x13000000u, widened, narrow, 0, 31);
                }
            case "neg":
                {
                    Need(operands, 2);
                    var negated = Reg(operands[0]);
                    var negatedSource = Reg(operands[1]);
                    RequireSameWidth(negated, negatedSource);
                    return AddSubReg(negated, new Register(31, negated.Wide, false), negatedSource, operands.Count > 2 ? operands[2] : null, sub: true, setFlags: false);
                }
            case "mvn":
                {
                    Need(operands, 2);
                    var inverted = Reg(operands[0]);
                    var invertedSource = Reg(operands[1]);
                    RequireSameWidth(inverted, invertedSource);
                    return LogicalReg(0x2A200000u, inverted, new Register(31, inverted.Wide, false), invertedSource, operands.Count > 2 ? operands[2] : null);
                }
            case "tst":
                {
                    Need(operands, 2);
                    var tested = Reg(operands[0]);
                    if (IsImm(operands[1])) return LogicalImmediate("ands", new Register(31, tested.Wide, false), tested, ParseImm(operands[1]));
                    var testedAgainst = Reg(operands[1]);
                    RequireSameWidth(tested, testedAgainst);
                    return LogicalReg(0x6A000000u, new Register(31, tested.Wide, false), tested, testedAgainst, operands.Count > 2 ? operands[2] : null);
                }

            case "ldr" or "str" or "ldrb" or "strb" or "ldrh" or "strh" or "ldur" or "stur" or "ldurb" or "sturb" or "ldurh" or "sturh":
                return LoadStore(mnemonic, Need(operands, 2));
            case "ldp" or "stp":
                return LoadStorePair(mnemonic, Need(operands, 3), operands.Count > 3 ? operands[3] : null);
        }
        throw new AsmException($"unsupported instruction '{mnemonic}'");
    }

    private static uint ConditionCode(string name)
    {
        string canonical = name.Trim().ToLowerInvariant() switch { "hs" => "cs", "lo" => "cc", var other => other };
        int index = Array.IndexOf(Conditions, canonical);
        return index < 0 ? throw new AsmException($"unknown condition '{name}'") : (uint)index;
    }

    private static uint ConditionalSelect(uint opcode, Register destination, Register first, Register second, uint condition)
    {
        RequireSameWidth(destination, first, second);
        return opcode | (destination.Wide ? 0x80000000u : 0) | second.Num << 16 | condition << 12 | first.Num << 5 | destination.Num;
    }

    private static uint MultiplyAdd(uint opcode, Register destination, Register first, Register second, Register addend)
    {
        RequireSameWidth(destination, first, second, addend);
        return opcode | (destination.Wide ? 0x80000000u : 0) | second.Num << 16 | addend.Num << 10 | first.Num << 5 | destination.Num;
    }

    private static uint DataProcessing2Source(uint opcode, Register destination, Register first, Register second)
    {
        RequireSameWidth(destination, first, second);
        return opcode | (destination.Wide ? 0x80000000u : 0) | second.Num << 16 | first.Num << 5 | destination.Num;
    }

    private static uint Bitfield(uint opcode, Register destination, Register source, uint immr, uint imms) =>
        opcode | (destination.Wide ? 0x80400000u : 0) | immr << 16 | imms << 10 | source.Num << 5 | destination.Num;

    private static void RequireSameWidth(params Register[] registers)
    {
        if (registers.Any(register => register.Wide != registers[0].Wide)) throw new AsmException("register widths differ");
    }

    private static uint AddSubImm(Register destination, Register source, long immediateValue, int shift, bool sub, bool setFlags)
    {
        if (shift is not (0 or 12)) throw new AsmException($"shift {shift} must be 0 or 12");
        if (immediateValue < 0 || immediateValue > 0xFFF) throw new AsmException($"immediate {immediateValue} must be 0..4095");
        uint opcodeBits = (sub ? 0x40000000u : 0) | (setFlags ? 0x20000000u : 0) | 0x11000000u | (destination.Wide ? 0x80000000u : 0);
        return opcodeBits | (shift == 12 ? 1u << 22 : 0) | (uint)immediateValue << 10 | source.Num << 5 | destination.Num;
    }

    private static uint AddSubReg(Register destination, Register firstSource, Register secondSource, string? shift, bool sub, bool setFlags)
    {
        uint opcodeBits = (sub ? 0x40000000u : 0) | (setFlags ? 0x20000000u : 0) | 0x0B000000u | (destination.Wide ? 0x80000000u : 0);
        var (type, amount) = ParseShift(shift);
        return opcodeBits | type << 22 | secondSource.Num << 16 | amount << 10 | firstSource.Num << 5 | destination.Num;
    }

    private static uint LogicalReg(uint opcode, Register destination, Register firstSource, Register secondSource, string? shift)
    {
        var (type, amount) = ParseShift(shift);
        return opcode | (destination.Wide ? 0x80000000u : 0) | type << 22 | secondSource.Num << 16 | amount << 10 | firstSource.Num << 5 | destination.Num;
    }

    private static uint LoadStore(string mnemonic, List<string> operands)
    {
        if (operands.Count > 3) throw new AsmException($"too many operands for {mnemonic}");
        var transferRegister = Reg(operands[0]);
        string access = mnemonic.Replace("ur", "r", StringComparison.Ordinal);
        bool unscaled = access != mnemonic;
        (uint opcode, int scale) = access switch
        {
            "ldr" => (transferRegister.Wide ? 0xF9400000u : 0xB9400000u, transferRegister.Wide ? 8 : 4),
            "str" => (transferRegister.Wide ? 0xF9000000u : 0xB9000000u, transferRegister.Wide ? 8 : 4),
            "ldrb" => (0x39400000u, 1),
            "strb" => (0x39000000u, 1),
            "ldrh" => (0x79400000u, 2),
            _ => (0x79000000u, 2),
        };
        if (access is "ldrb" or "strb" or "ldrh" or "strh" && transferRegister.Wide) throw new AsmException($"{mnemonic} takes a w register, got {operands[0]}");
        string memory = operands[1];
        bool preIndex = memory.EndsWith('!');
        if (preIndex) memory = memory[..^1];
        bool postIndex = operands.Count == 3;
        if (postIndex && (preIndex || memory.Contains(','))) throw new AsmException("post-index needs a base register alone, such as [x1], #8");
        if ((preIndex || postIndex) && unscaled) throw new AsmException($"{mnemonic} has no pre-index or post-index form");
        var (baseRegister, immediateOffset) = ParseMemory(memory);
        if (postIndex) immediateOffset = ParseImm(operands[2]);
        if (!unscaled && !preIndex && !postIndex)
        {
            if (immediateOffset < 0) throw new AsmException($"offset {immediateOffset} is negative; use ldur or stur for a negative offset");
            if (immediateOffset % scale != 0 || immediateOffset / scale > 0xFFF) throw new AsmException($"offset {immediateOffset} must be 0..{0xFFF * scale} and a multiple of {scale}");
            return opcode | (uint)(immediateOffset / scale) << 10 | baseRegister.Num << 5 | transferRegister.Num;
        }
        if (immediateOffset is < -256 or > 255) throw new AsmException($"offset {immediateOffset} must be -256..255");
        uint index = postIndex ? 0x400u : preIndex ? 0xC00u : 0u;
        return (opcode & ~0x01000000u) | (uint)(immediateOffset & 0x1FF) << 12 | index | baseRegister.Num << 5 | transferRegister.Num;
    }

    private static uint LoadStorePair(string mnemonic, List<string> operands, string? postIndexImmediate)
    {
        var transferRegister = Reg(operands[0]); var secondTransferRegister = Reg(operands[1]);
        if (transferRegister.Wide != secondTransferRegister.Wide) throw new AsmException($"register widths differ: {operands[0]}, {operands[1]}");
        bool pre = operands[2].EndsWith('!');
        var (baseRegister, immediateOffset) = ParseMemory(operands[2].TrimEnd('!'));
        bool post = false;
        if (postIndexImmediate is not null) { immediateOffset = ParseImm(postIndexImmediate); post = true; }
        int scale = transferRegister.Wide ? 8 : 4;
        if (immediateOffset % scale != 0 || immediateOffset / scale < -64 || immediateOffset / scale > 63) throw new AsmException($"offset {immediateOffset} must be a multiple of {scale} in range");
        uint mode = post ? 0x00800000u : pre ? 0x01800000u : 0x01000000u;
        uint load = mnemonic == "ldp" ? 0x00400000u : 0;
        uint sf = transferRegister.Wide ? 0xA8000000u : 0x28000000u;
        return sf | mode | load | ((uint)(immediateOffset / scale) & 0x7F) << 15 | secondTransferRegister.Num << 10 | baseRegister.Num << 5 | transferRegister.Num;
    }

    private readonly record struct Register(uint Num, bool Wide, bool IsSp);

    private static Register Reg(string text)
    {
        text = text.Trim().ToLowerInvariant();
        switch (text)
        {
            case "sp": return new Register(31, true, true);
            case "wsp": return new Register(31, false, true);
            case "xzr": return new Register(31, true, false);
            case "wzr": return new Register(31, false, false);
            case "lr": return new Register(30, true, false);
            case "fp": return new Register(29, true, false);
        }
        if (text.Length >= 2 && (text[0] is 'x' or 'w') && uint.TryParse(text.AsSpan(1), out uint number) && number <= 30)
            return new Register(number, text[0] == 'x', false);
        throw new AsmException($"expected a register, got '{text}'");
    }

    private static bool IsImm(string text)
    {
        text = text.Trim();
        return text.StartsWith('#') || (text.Length > 0 && (char.IsDigit(text[0]) || text[0] == '-'));
    }

    private static long ParseImm(string text)
    {
        text = text.Trim().TrimStart('#');
        bool isNegative = text.StartsWith('-');
        if (isNegative) text = text[1..];
        long number;
        if (text.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            if (!ulong.TryParse(text.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsed)) throw new AsmException($"bad number '{text}'");
            number = (long)parsed;
        }
        else if (!long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out number)) throw new AsmException($"bad number '{text}'");
        return isNegative ? -number : number;
    }

    private static uint Imm16(string text)
    {
        long number = ParseImm(text);
        if (number is < 0 or > 0xFFFF) throw new AsmException($"immediate {number} must fit in 16 bits");
        return (uint)number;
    }

    private static int ParseShiftAmount(string text, string kind)
    {
        text = text.Trim().ToLowerInvariant();
        if (!text.StartsWith(kind)) throw new AsmException($"expected '{kind} #n', got '{text}'");
        return (int)ParseImm(text[kind.Length..]);
    }

    private static (uint Type, uint Amount) ParseShift(string? text)
    {
        if (text is null) return (0, 0);
        text = text.Trim().ToLowerInvariant();
        uint type = text.StartsWith("lsl") ? 0u : text.StartsWith("lsr") ? 1u : text.StartsWith("asr") ? 2u : throw new AsmException($"unsupported shift '{text}'");
        long amount = ParseImm(text[3..]);
        if (amount is < 0 or > 63) throw new AsmException($"shift amount {amount} out of range");
        return (type, (uint)amount);
    }

    private static (Register Base, long Offset) ParseMemory(string text)
    {
        text = text.Trim();
        if (!text.StartsWith('[') || !text.EndsWith(']')) throw new AsmException($"expected [base, #offset], got '{text}'");
        var parts = text[1..^1].Split(',', StringSplitOptions.TrimEntries);
        var baseRegister = Reg(parts[0]);
        if (!baseRegister.Wide && !baseRegister.IsSp) throw new AsmException($"base register {parts[0]} must be 64-bit");
        return (baseRegister, parts.Length > 1 ? ParseImm(parts[1]) : 0);
    }

    private static uint Offset(string target, ulong programCounter, int bits, int shift)
    {
        long destination = ParseImm(target);
        long delta = destination - (long)programCounter;
        if (delta % 4 != 0) throw new AsmException($"branch target {target} must be 4-byte aligned");
        delta /= 4;
        long limit = 1L << (bits - 1);
        if (delta < -limit || delta >= limit) throw new AsmException($"branch target {target} out of range");
        return ((uint)delta & (uint)((1L << bits) - 1)) << shift;
    }

    private static uint MovImmediate(Register destination, long value)
    {
        if (destination.IsSp) throw new AsmException("mov to sp takes a register, not an immediate");
        int size = destination.Wide ? 64 : 32;
        if (!TryBits(value, size, out ulong bits)) throw new AsmException($"immediate {value} must be 0..{(destination.Wide ? "2^64-1" : "4294967295")} for a {(destination.Wide ? "x" : "w")} register");
        var zero = new Register(31, destination.Wide, false);
        if (TryFitMove(bits, destination.Wide, out uint moveOpcode, out long moveImmediate, out int shift))
            return moveOpcode | (destination.Wide ? 0x80000000u : 0) | (uint)(shift / 16) << 21 | (uint)moveImmediate << 5 | destination.Num;
        return LogicalImmediate("orr", destination, zero, value);
    }

    private static bool TryFitMove(ulong value, bool wide, out uint opcode, out long immediate, out int shift)
    {
        int halves = wide ? 4 : 2;
        for (int h = 0; h < halves; h++)
        {
            ulong rest = value & ~(0xFFFFUL << (h * 16));
            if (rest != 0) continue;
            (opcode, immediate, shift) = (0x52800000u, (long)((value >> (h * 16)) & 0xFFFF), h * 16);
            return true;
        }
        ulong inverted = wide ? ~value : (~value & 0xFFFFFFFF);
        for (int h = 0; h < halves; h++)
        {
            ulong rest = inverted & ~(0xFFFFUL << (h * 16));
            if (rest != 0) continue;
            (opcode, immediate, shift) = (0x12800000u, (long)((inverted >> (h * 16)) & 0xFFFF), h * 16);
            return true;
        }
        (opcode, immediate, shift) = (0, 0, 0);
        return false;
    }

    private static List<string> Need(List<string> operands, int count) =>
        operands.Count >= count ? operands : throw new AsmException($"expected {count} operand(s), got {operands.Count}");

    private static List<string> SplitOperands(string text)
    {
        var list = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '[') depth++;
            else if (text[i] == ']') depth--;
            else if (text[i] == ',' && depth == 0) { list.Add(text[start..i].Trim()); start = i + 1; }
        }
        if (start < text.Length) list.Add(text[start..].Trim());
        return list;
    }
}
