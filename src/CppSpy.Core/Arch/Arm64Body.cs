using System.Buffers.Binary;
using System.Globalization;

namespace CppSpy.Core.Arch;

public static class Arm64Body
{
    private const uint Nop = 0xD503201F;
    private static readonly string[] Conditions =
        { "eq", "ne", "cs", "cc", "mi", "pl", "vs", "vc", "hi", "ls", "ge", "lt", "gt", "le", "al", "nv" };

    public static string Listing(ReadOnlySpan<byte> code, ulong address)
    {
        int count = code.Length / 4;
        var words = new uint[count];
        for (int i = 0; i < count; i++) words[i] = BinaryPrimitives.ReadUInt32LittleEndian(code.Slice(i * 4, 4));
        ulong end = address + (ulong)count * 4;
        var names = new Dictionary<string, ulong>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
        {
            if (PcRelativeTarget(words[i], address + (ulong)i * 4) is not { } target || target < address || target > end || (target - address) % 4 != 0) continue;
            names[LabelName(target)] = target;
        }
        var lines = new List<string>();
        for (int i = 0; i < count; i++)
        {
            ulong pc = address + (ulong)i * 4;
            if (names.ContainsKey(LabelName(pc))) lines.Add(LabelName(pc) + ":");
            lines.Add(Text(words[i], pc, names) ?? $".inst 0x{words[i]:X8}");
        }
        if (names.ContainsKey(LabelName(end))) lines.Add(LabelName(end) + ":");
        return string.Join('\n', lines);
    }

    public static Result<byte[]> Assemble(string text, ulong address)
    {
        var names = new Dictionary<string, ulong>(StringComparer.Ordinal);
        var parts = new List<(int Line, string Body, ulong Address)>();
        string[] lines = text.Split('\n');
        ulong pc = address;
        for (int index = 0; index < lines.Length; index++)
        {
            int number = index + 1;
            string code = lines[index];
            int comment = code.IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0) code = code[..comment];
            foreach (var segment in code.Split(';'))
            {
                string body = segment.Trim();
                while (LabelDefinition(body) is { } label)
                {
                    if (!names.TryAdd(label.Name, pc)) return Result<byte[]>.Fail($"line {number}: duplicate label {label.Name}");
                    body = label.Remainder;
                }
                if (body.Length == 0) continue;
                parts.Add((number, body, pc));
                pc += 4;
            }
        }
        if (parts.Count == 0) return Result<byte[]>.Fail("nothing to assemble");

        var output = new List<byte>(parts.Count * 4);
        foreach (var (line, body, at) in parts)
        {
            var encoded = EncodeWord(body, at, names);
            if (!encoded.IsOk) return Result<byte[]>.Fail($"line {line}: {encoded.Error}");
            var bytes = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, encoded.Value);
            output.AddRange(bytes);
        }
        return Result<byte[]>.Ok(output.ToArray());
    }

    public static bool HasRegisterJump(ReadOnlySpan<byte> code)
    {
        for (int i = 0; i + 4 <= code.Length; i += 4)
            if (A64.IsBr(BinaryPrimitives.ReadUInt32LittleEndian(code.Slice(i, 4)))) return true;
        return false;
    }

    public static byte[] Pad(byte[] code, int length)
    {
        var output = new byte[length];
        for (int offset = code.Length; offset + 4 <= length; offset += 4) BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(offset), Nop);
        code.CopyTo(output, 0);
        return output;
    }

    private static string LabelName(ulong address) => $"loc_{address:X}";

    private static string AddressText(ulong address) => $"0x{address:X}";

    private static string Target(ulong address, IReadOnlyDictionary<string, ulong> names)
    {
        string name = LabelName(address);
        return names.ContainsKey(name) ? name : AddressText(address);
    }

    private static ulong? PcRelativeTarget(uint word, ulong pc)
    {
        if (A64.IsAdr(word)) return A64.AdrTarget(pc, word);
        if (A64.IsLiteralLoad(word)) return A64.LdrLiteralTarget(pc, word);
        return A64.BranchTarget(pc, word);
    }

    private static string? Text(uint word, ulong pc, IReadOnlyDictionary<string, ulong> names)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, word);
        var decoded = Arm64Disassembler.Disassemble(bytes, pc);
        if (decoded.Count == 1)
        {
            string plain = $"{decoded[0].Mnemonic} {decoded[0].OpStr}".Trim();
            if (PcRelativeTarget(word, pc) is { } target && names.ContainsKey(LabelName(target)))
            {
                string labelled = plain[..(plain.LastIndexOf(' ') + 1)] + LabelName(target);
                if (Verified(labelled, word, pc, names)) return labelled;
            }
            if (Verified(plain, word, pc, names)) return plain;
        }
        return RelativeText(word, pc, names);
    }

    private static string? RelativeText(uint word, ulong pc, IReadOnlyDictionary<string, ulong> names)
    {
        string? text = A64.IsAdr(word)
            ? $"adr x{word & 0x1F}, {Target(A64.AdrTarget(pc, word), names)}"
            : BranchText(word, pc, names) ?? LiteralText(word, pc, names);
        return text is not null && Verified(text, word, pc, names) ? text : null;
    }

    private static string? BranchText(uint word, ulong pc, IReadOnlyDictionary<string, ulong> names)
    {
        if (A64.IsB(word)) return $"b {Target(A64.BranchTarget(pc, word)!.Value, names)}";
        if (A64.IsBl(word)) return $"bl {Target(A64.BranchTarget(pc, word)!.Value, names)}";
        if (A64.IsBCond(word)) return $"b.{Conditions[word & 0xF]} {Target(A64.BranchTarget(pc, word)!.Value, names)}";
        if (A64.IsCbzCbnz(word))
        {
            string op = (word & 0x01000000) == 0 ? "cbz" : "cbnz";
            string register = (word >> 31) == 0 ? "w" : "x";
            return $"{op} {register}{word & 0x1F}, {Target(A64.BranchTarget(pc, word)!.Value, names)}";
        }
        if (A64.IsTbzTbnz(word))
        {
            int bit = (int)(((word >> 31) << 5) | ((word >> 19) & 0x1F));
            string op = (word & 0x01000000) == 0 ? "tbz" : "tbnz";
            string register = bit < 32 ? "w" : "x";
            return $"{op} {register}{word & 0x1F}, #{bit}, {Target(A64.BranchTarget(pc, word)!.Value, names)}";
        }
        return null;
    }

    private static string? LiteralText(uint word, ulong pc, IReadOnlyDictionary<string, ulong> names)
    {
        bool vector = (word & 0x04000000) != 0;
        var form = ((word >> 30), vector) switch
        {
            (0, false) => ("ldr", "w"),
            (1, false) => ("ldr", "x"),
            (2, false) => ("ldrsw", "x"),
            (0, true) => ("ldr", "s"),
            (1, true) => ("ldr", "d"),
            (2, true) => ("ldr", "q"),
            _ => ("", ""),
        };
        if (form.Item1.Length == 0) return null;
        return $"{form.Item1} {form.Item2}{word & 0x1F}, {Target(A64.LdrLiteralTarget(pc, word), names)}";
    }

    private static bool Verified(string text, uint word, ulong pc, IReadOnlyDictionary<string, ulong> names) =>
        EncodeWord(text, pc, names) is { IsOk: true, Value: var encoded } && encoded == word;

    private static Result<uint> EncodeWord(string body, ulong pc, IReadOnlyDictionary<string, ulong> names)
    {
        if (body.StartsWith(".inst ", StringComparison.Ordinal))
            return TryParseWord(body, out uint raw) ? Result<uint>.Ok(raw) : Result<uint>.Fail($"bad word in '{body}', write .inst 0x followed by 8 hex digits");
        int space = body.IndexOfAny(new[] { ' ', '\t' });
        string mnemonic = (space < 0 ? body : body[..space]).ToLowerInvariant();
        var operands = SplitOperands(space < 0 ? "" : body[(space + 1)..]);
        bool literal = mnemonic is ("ldr" or "ldrsw") && operands.Count == 2 && !operands[1].StartsWith('[');
        if (operands.Count > 0 && (literal || IsBranchOperand(mnemonic)))
        {
            string last = operands[^1];
            if (names.TryGetValue(last, out ulong label)) operands[^1] = AddressText(label);
            else if (IsIdentifier(last)) return Result<uint>.Fail($"unknown label {last}");
        }
        if (literal) return LiteralWord(mnemonic, operands[0], operands[1], pc);
        var assembled = Arm64Assembler.Assemble(operands.Count == 0 ? mnemonic : $"{mnemonic} {string.Join(", ", operands)}", pc);
        if (!assembled.IsOk) return Result<uint>.Fail(assembled.Error!);
        return Result<uint>.Ok(BinaryPrimitives.ReadUInt32LittleEndian(assembled.Value!));
    }

    private static bool IsBranchOperand(string mnemonic) =>
        mnemonic is "b" or "bl" or "adr" or "cbz" or "cbnz" or "tbz" or "tbnz" || mnemonic.StartsWith("b.", StringComparison.Ordinal);

    private static Result<uint> LiteralWord(string mnemonic, string register, string target, ulong pc)
    {
        if (!TryRegister(register, out char kind, out uint number)) return Result<uint>.Fail($"bad register {register}");
        uint word = (mnemonic, kind) switch
        {
            ("ldr", 'w') => 0x18000000u,
            ("ldr", 'x') => 0x58000000u,
            ("ldrsw", 'x') => 0x98000000u,
            ("ldr", 's') => 0x1C000000u,
            ("ldr", 'd') => 0x5C000000u,
            ("ldr", 'q') => 0x9C000000u,
            _ => 0u,
        };
        if (word == 0) return Result<uint>.Fail($"{mnemonic} {register} cannot load from a literal");
        if (!TryAddress(target, out ulong address)) return Result<uint>.Fail($"bad address {target}");
        long delta = unchecked((long)(address - pc));
        if (delta % 4 != 0) return Result<uint>.Fail($"address {target} must be 4-byte aligned");
        delta /= 4;
        if (delta < -(1L << 18) || delta >= 1L << 18) return Result<uint>.Fail($"address {target} is out of literal range");
        return Result<uint>.Ok(word | (((uint)delta & 0x7FFFFu) << 5) | number);
    }

    private static bool TryRegister(string text, out char kind, out uint number)
    {
        kind = '\0';
        number = 0;
        text = text.ToLowerInvariant();
        if (text.Length < 2 || text[0] is not ('w' or 'x' or 's' or 'd' or 'q')) return false;
        kind = text[0];
        return uint.TryParse(text.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out number) && number <= (kind is 'w' or 'x' ? 30u : 31u);
    }

    private static bool TryAddress(string text, out ulong address)
    {
        string value = text.Trim().TrimStart('#');
        address = 0;
        if (value.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ulong.TryParse(value.AsSpan(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address);
        return ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out address);
    }

    private static (string Name, string Remainder)? LabelDefinition(string body)
    {
        int colon = body.IndexOf(':');
        if (colon <= 0) return null;
        string name = body[..colon].Trim();
        return IsIdentifier(name) ? (name, body[(colon + 1)..].Trim()) : null;
    }

    private static bool IsIdentifier(string text) =>
        text.Length > 0 && (char.IsAsciiLetter(text[0]) || text[0] == '_') && text.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    private static List<string> SplitOperands(string text)
    {
        var operands = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '[') depth++;
            else if (text[i] == ']') depth--;
            else if (text[i] == ',' && depth == 0)
            {
                operands.Add(text[start..i].Trim());
                start = i + 1;
            }
        }
        string last = text[start..].Trim();
        if (last.Length > 0 || operands.Count > 0) operands.Add(last);
        return operands;
    }

    private static bool TryParseWord(string line, out uint word)
    {
        string value = line[6..].Trim();
        word = 0;
        return value.StartsWith("0x", StringComparison.OrdinalIgnoreCase) &&
               uint.TryParse(value[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out word);
    }
}
