using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using CppSpy.Core.Analysis;
using CppSpy.Core.Arch;
using CppSpy.Core.Naming;

namespace CppSpy.Core.Decompiler;

public static class PseudoC
{
    public const string Banner = "// Best-effort pseudocode: unstructured, argument counts and types are guesses. Verify against the disassembly.";

    public static string Generate(BinaryImage image, Function function)
    {
        if (ArchGate.Refusal(image, "pseudocode") is { } refusal) return refusal;
        if (function.Instructions.Count == 0)
            return $"{Banner}\n// (function not disassembled)";
        var generator = new Generator(image, function);
        return generator.Run();
    }

    private sealed class Generator
    {
        private readonly BinaryImage _image;
        private readonly Function _fn;
        private readonly IReadOnlyDictionary<ulong, NativeCallSiteArguments> _callSiteArguments;
        private readonly StringBuilder _sb = new();
        private readonly HashSet<ulong> _labels = new();
        private readonly HashSet<int> _writtenRegs = new();
        private (string Lhs, string Rhs, string Signed, string Unsigned)? _flags;
        private readonly HashSet<int> _assignedSinceCall = new();
        private int _unlifted, _elided;

        public Generator(BinaryImage image, Function function)
        {
            _image = image;
            _fn = function;

            var code = image.ReadAt(function.Addr, (int)Math.Min(function.Size, int.MaxValue));
            _callSiteArguments = code is { } memory
                ? NativeStringReferenceScanner.AnalyzeCallSiteArguments(
                    image,
                    function,
                    image.SortedStrings,
                    memory.Span)
                : new Dictionary<ulong, NativeCallSiteArguments>();
        }

        public string Run()
        {
            foreach (var labelInstruction in _fn.Instructions)
                if (Word(labelInstruction) is var word && A64.BranchTarget(labelInstruction.Addr, word) is { } target && !A64.IsBl(word) && _fn.Contains(target))
                    _labels.Add(target);

            int paramCount = 0;
            var written = new HashSet<int>();
            bool x0Wide = false, x0Narrow = false;
            foreach (var usageInstruction in _fn.Instructions)
            {
                var (reads, writes) = RegUse(usageInstruction);
                foreach (int readRegister in reads) if (readRegister < 8 && !written.Contains(readRegister)) paramCount = Math.Max(paramCount, readRegister + 1);
                foreach (var (writtenRegister, wide) in writes)
                {
                    written.Add(writtenRegister);
                    if (writtenRegister == 0) { if (wide) x0Wide = true; else x0Narrow = true; }
                }
            }

            string retType = x0Wide ? "uint64_t" : x0Narrow ? "uint32_t" : "void";
            var body = new StringBuilder();
            foreach (var liftInstruction in _fn.Instructions)
            {
                if (_labels.Contains(liftInstruction.Addr))
                {
                    body.AppendLine($"loc_{liftInstruction.Addr:X}:");
                    _flags = null;
                }
                var statements = Lift(liftInstruction, retType);
                foreach (var statement in statements) body.AppendLine("    " + statement);
            }

            var locals = _writtenRegs.Where(r => r >= paramCount).OrderBy(r => r).Select(r => $"x{r}").ToList();

            _sb.AppendLine(Banner);
            if (_fn.Note is { } note) _sb.AppendLine($"// {note}");
            if (_fn.Demangled is { } demangled) _sb.AppendLine($"// {demangled}");
            if (_elided > 0) _sb.AppendLine($"// {_elided} frame setup/teardown instruction(s) elided");
            if (_unlifted > 0) _sb.AppendLine($"// {_unlifted} instruction(s) could not be lifted and are kept as asm comments");
            var pars = string.Join(", ", Enumerable.Range(0, paramCount).Select(r => $"uint64_t x{r}"));
            _sb.AppendLine($"{retType} {_fn.DisplayName}({(pars.Length == 0 ? "void" : pars)})");
            _sb.AppendLine("{");
            if (locals.Count > 0) _sb.AppendLine($"    uint64_t {string.Join(", ", locals)};");
            _sb.Append(body);
            _sb.AppendLine("}");
            return _sb.ToString();
        }

        private List<string> Lift(Instruction instruction, string retType)
        {
            string mnemonic = instruction.Mnemonic;
            var operands = Split(instruction.OpStr);
            string? note = DataNote(instruction.Addr);

            List<string> One(string line) => new() { note is null ? line : $"{line} // -> {note}" };
            List<string> Asm()
            {
                _unlifted++;
                return new() { $"/* asm: {mnemonic} {instruction.OpStr} */" };
            }
            List<string> Skip() { _elided++; return new(); }

            uint word = Word(instruction);

            switch (mnemonic)
            {
                case "nop":
                case "bti":
                case "paciasp":
                case "autiasp":
                case "hint":
                    return Skip();
                case "ret":
                    return new() { retType == "void" ? "return;" : "return x0;" };
                case "b" when operands.Count == 1 && Target(operands[0]) is { } branchTarget:
                    return new() { _fn.Contains(branchTarget) ? $"goto loc_{branchTarget:X};" : $"return {CalleeName(branchTarget)}({Args(instruction.Addr)});" };
                case "br" when operands.Count == 1:
                    return new() { $"goto *{ReadReg(operands[0], true)}; /* indirect jump */" };
                case "bl" when operands.Count == 1 && Target(operands[0]) is { } callTarget:
                    {
                        string call = $"{CalleeName(callTarget)}({Args(instruction.Addr)})";
                        _assignedSinceCall.Clear();
                        _writtenRegs.Add(0);
                        _flags = null;
                        return One($"x0 = {call};");
                    }
                case "blr" when operands.Count == 1:
                    {
                        string call = $"((uint64_t (*)(void)){ReadReg(operands[0], true)})({Args(instruction.Addr)})";
                        _assignedSinceCall.Clear();
                        _writtenRegs.Add(0);
                        _flags = null;
                        return One($"x0 = {call};");
                    }
                case "svc":
                    return new() { $"syscall({operands.ElementAtOrDefault(0)?.TrimStart('#')}); /* svc */" };
            }

            if (IsFrameInsn(mnemonic, operands)) return Skip();

            switch (mnemonic)
            {
                case "mov" or "movz" when operands.Count == 2:
                    return Assign(operands[0], Operand(operands[1], false), IsImm(operands[1]), One);
                case "movn" when operands.Count == 2:
                    return Assign(operands[0], $"~{Operand(operands[1], false)}", true, One);
                case "movk" when operands.Count >= 2:
                    {
                        int shift = operands.Count > 2 ? ParseShift(operands[2]) : 0;
                        string registerName = RegName(operands[0]);
                        NoteWrite(operands[0]);
                        return One($"{registerName} = ({registerName} & ~(0xFFFFull << {shift})) | ({Operand(operands[1], false)} << {shift});");
                    }
                case "mvn" when operands.Count == 2:
                    return Assign(operands[0], $"~{Operand(operands[1], false)}", false, One);
                case "adrp" or "adr" when operands.Count == 2:
                    return Assign(operands[0], Operand(operands[1], false), true, One);
                case "neg" when operands.Count == 2:
                    return Assign(operands[0], $"-{Operand(operands[1], false)}", false, One);
                case "add" or "sub" or "mul" or "and" or "orr" or "eor" or "lsl" when operands.Count >= 3:
                    {
                        string arithmeticOperator = mnemonic switch { "add" => "+", "sub" => "-", "mul" => "*", "and" => "&", "orr" => "|", "eor" => "^", _ => "<<" };
                        string? shiftedOperand = Operand(operands[2], false);
                        if (operands.Count > 3) shiftedOperand = Shifted(shiftedOperand, operands[3]);
                        if (shiftedOperand is null) return Asm();
                        string expr = $"{Operand(operands[1], false)} {arithmeticOperator} {shiftedOperand}";
                        return Assign(operands[0], expr, false, One);
                    }
                case "lsr" or "asr" or "sdiv" or "udiv" when operands.Count == 3:
                    {
                        string shiftOperator = mnemonic is "lsr" or "asr" ? ">>" : "/";
                        string cast = mnemonic is "asr" or "sdiv" ? (IsWide(operands[0]) ? "(int64_t)" : "(int32_t)") : "";
                        return Assign(operands[0], $"{cast}{Operand(operands[1], true)} {shiftOperator} {Operand(operands[2], true)}", false, One);
                    }
                case "cmp" when operands.Count >= 2:
                    SetFlags(operands[0], Operand(operands[0], true), Operand(operands[1], true));
                    return new() { $"/* cmp {instruction.OpStr} */" };
                case "tst" when operands.Count == 2:
                    _flags = ($"({Operand(operands[0], true)} & {Operand(operands[1], true)})", "0", "int64_t", "uint64_t");
                    return new() { $"/* tst {instruction.OpStr} */" };
                case "subs" when operands.Count == 3 && IsZeroReg(operands[0]):
                    SetFlags(operands[1], Operand(operands[1], true), Operand(operands[2], true));
                    return new() { $"/* cmp {operands[1]}, {operands[2]} */" };
                case "subs" when operands.Count == 3:
                    SetFlags(operands[0], Operand(operands[1], true), Operand(operands[2], true));
                    return Assign(operands[0], $"{Operand(operands[1], false)} - {Operand(operands[2], false)}", false, One);
                case "cset" when operands.Count == 2:
                    return Cond(operands[1]) is { } setCondition ? Assign(operands[0], $"({setCondition})", false, One) : Asm();
                case "csel" when operands.Count == 4:
                    return Cond(operands[3]) is { } selectCondition
                        ? Assign(operands[0], $"({selectCondition}) ? {Operand(operands[1], false)} : {Operand(operands[2], false)}", false, One)
                        : Asm();
                case "cbz" or "cbnz" when operands.Count == 2 && Target(operands[1]) is { } compareTarget:
                    return new() { $"if ({Operand(operands[0], true)} {(mnemonic == "cbz" ? "==" : "!=")} 0) goto loc_{compareTarget:X};" };
                case "tbz" or "tbnz" when operands.Count == 3 && Target(operands[2]) is { } testTarget:
                    return new() { $"if ({(mnemonic == "tbz" ? "!" : "")}({Operand(operands[0], true)} & (1ull << {operands[1].TrimStart('#')}))) goto loc_{testTarget:X};" };
                case var branchMnemonic when branchMnemonic.StartsWith("b.", StringComparison.Ordinal) && operands.Count == 1 && Target(operands[0]) is { } branchConditionTarget:
                    return Cond(branchMnemonic[2..]) is { } conditionText
                        ? new() { $"if ({conditionText}) goto loc_{branchConditionTarget:X};" }
                        : new() { $"if (/* flags: {branchMnemonic[2..]} */) goto loc_{branchConditionTarget:X};" };
            }

            if (TryMemory(mnemonic, operands, out var memoryLines)) return memoryLines;
            return Asm();
        }

        private bool TryMemory(string mnemonic, List<string> operands, out List<string> result)
        {
            result = new();
            bool load = mnemonic.StartsWith("ldr", StringComparison.Ordinal) || mnemonic.StartsWith("ldur", StringComparison.Ordinal);
            bool store = mnemonic.StartsWith("str", StringComparison.Ordinal) || mnemonic.StartsWith("stur", StringComparison.Ordinal);
            bool pairLoad = mnemonic == "ldp", pairStore = mnemonic == "stp";
            if (!(load || store || pairLoad || pairStore)) return false;

            string? Type(string registerName) => mnemonic switch
            {
                "ldrb" or "strb" or "ldurb" or "sturb" => "uint8_t",
                "ldrh" or "strh" or "ldurh" or "sturh" => "uint16_t",
                "ldrsb" => "int8_t",
                "ldrsh" => "int16_t",
                "ldrsw" => "int32_t",
                _ => registerName.StartsWith('x') ? "uint64_t" : registerName.StartsWith('w') ? "uint32_t" : null,
            };

            if (load || store)
            {
                if (operands.Count < 2 || !IsGpr(operands[0])) { _unlifted++; result.Add($"/* asm: {mnemonic} {string.Join(", ", operands)} */"); return true; }
                var (address, before, post) = Address(operands[1], operands.Count > 2 ? operands[2] : null);
                string? type = Type(operands[0]);
                if (type is null || address is null) { _unlifted++; result.Add($"/* asm: {mnemonic} {string.Join(", ", operands)} */"); return true; }
                string deref = $"*({type} *)({address})";
                if (before is not null) result.Add(before);
                if (load) result.AddRange(Assign(operands[0], deref, false, s => new() { s }));
                else result.Add($"{deref} = {Operand(operands[0], false)};");
                if (post is not null) result.Add(post);
                return true;
            }

            if (operands.Count < 3 || !IsGpr(operands[0]) || !IsGpr(operands[1])) { _unlifted++; result.Add($"/* asm: {mnemonic} {string.Join(", ", operands)} */"); return true; }
            var (baseExpr, beforeFix, postFix) = Address(operands[2], operands.Count > 3 ? operands[3] : null);
            string? pairType = Type(operands[0]);
            if (pairType is null || baseExpr is null) { _unlifted++; result.Add($"/* asm: {mnemonic} {string.Join(", ", operands)} */"); return true; }
            if (beforeFix is not null) result.Add(beforeFix);
            int size = pairType == "uint64_t" ? 8 : 4;
            string firstAccess = $"*({pairType} *)({baseExpr})", secondAccess = $"*({pairType} *)({baseExpr} + {size})";
            if (pairLoad)
            {
                result.AddRange(Assign(operands[0], firstAccess, false, s => new() { s }));
                result.AddRange(Assign(operands[1], secondAccess, false, s => new() { s }));
            }
            else
            {
                result.Add($"{firstAccess} = {Operand(operands[0], false)};");
                result.Add($"{secondAccess} = {Operand(operands[1], false)};");
            }
            if (postFix is not null) result.Add(postFix);
            return true;
        }

        private (string? Expr, string? Before, string? After) Address(string memoryOperand, string? postIndexImmediate)
        {
            if (!memoryOperand.StartsWith('[')) return (null, null, null);
            bool pre = memoryOperand.EndsWith('!');
            string inner = memoryOperand.TrimEnd('!').TrimStart('[').TrimEnd(']');
            var parts = inner.Split(',', StringSplitOptions.TrimEntries);
            string baseReg = parts[0] == "sp" ? "sp" : RegName(parts[0]);
            string expr = baseReg, offset = "0";
            if (parts.Length > 1)
            {
                offset = parts[1].StartsWith('#') ? parts[1][1..] : Operand(parts[1], false);
                if (parts.Length > 2) offset = Shifted(offset, parts[2]) ?? offset;
            }
            string? before = null, after = null;
            if (pre) before = $"{baseReg} += {offset};";
            else if (!IsZero(offset)) expr = $"{baseReg} + {offset}";
            if (postIndexImmediate is not null && postIndexImmediate.StartsWith('#')) after = $"{baseReg} += {postIndexImmediate[1..]};";
            return (expr, before, after);
        }

        private List<string> Assign(string destination, string rightHandSide, bool isConst, Func<string, List<string>> emit)
        {
            if (IsZeroReg(destination)) return new();
            string destinationName = RegName(destination);
            NoteWrite(destination);
            if (!IsWide(destination) && !isConst) rightHandSide = $"(uint32_t)({rightHandSide})";
            if (destination.StartsWith('w') || destination.StartsWith('x'))
                if (int.TryParse(destination.AsSpan(1), out int registerIndex)) _assignedSinceCall.Add(registerIndex);
            return emit($"{destinationName} = {rightHandSide};");
        }

        private void NoteWrite(string registerName)
        {
            if ((registerName.StartsWith('x') || registerName.StartsWith('w')) && int.TryParse(registerName.AsSpan(1), out int registerIndex))
                _writtenRegs.Add(registerIndex);
        }

        private void SetFlags(string leftReg, string leftOperand, string rightOperand)
        {
            bool wide = IsWide(leftReg);
            _flags = (leftOperand, rightOperand, wide ? "int64_t" : "int32_t", wide ? "uint64_t" : "uint32_t");
        }

        private string? Cond(string conditionCode)
        {
            if (_flags is not { } flagState) return null;
            string Cmp(string comparison, bool signed)
            {
                string typeName = signed ? flagState.Signed : flagState.Unsigned;
                return comparison is "==" or "!=" ? $"{flagState.Lhs} {comparison} {flagState.Rhs}" : $"({typeName}){flagState.Lhs} {comparison} ({typeName}){flagState.Rhs}";
            }
            return conditionCode switch
            {
                "eq" => Cmp("==", true),
                "ne" => Cmp("!=", true),
                "lt" => Cmp("<", true),
                "le" => Cmp("<=", true),
                "gt" => Cmp(">", true),
                "ge" => Cmp(">=", true),
                "lo" or "cc" => Cmp("<", false),
                "ls" => Cmp("<=", false),
                "hi" => Cmp(">", false),
                "hs" or "cs" => Cmp(">=", false),
                _ => null,
            };
        }

        private string Args(ulong callAddress)
        {
            int count = 0;
            while (_assignedSinceCall.Contains(count) && count < 8) count++;
            if (count == 0) return "";

            var resolved = _callSiteArguments.TryGetValue(callAddress, out var callSite)
                ? callSite.Arguments.ToDictionary(argument => argument.Register)
                : new Dictionary<int, NativeCallArgument>();

            return string.Join(", ", Enumerable.Range(0, count).Select(register =>
            {
                if (!resolved.TryGetValue(register, out var argument))
                    return $"x{register}";

                return argument.String is { } detectedString
                    ? QuoteString(detectedString.Text)
                    : argument.Value.ToString(CultureInfo.InvariantCulture);
            }));
        }

        private static string QuoteString(string value)
        {
            var builder = new StringBuilder(value.Length + 2).Append('"');
            foreach (char character in value)
            {
                switch (character)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (char.IsControl(character))
                            builder.Append("\\u").Append(((int)character).ToString("X4", CultureInfo.InvariantCulture));
                        else
                            builder.Append(character);
                        break;
                }
            }
            return builder.Append('"').ToString();
        }

        private string CalleeName(ulong target)
        {
            var callee = _image.FunctionAt(target);
            if (callee is null) return NativeNames.Unnamed(target);
            string name = callee.DisplayName;
            if (callee.IsPlt && name.EndsWith("@plt", StringComparison.Ordinal)) name = name[..^4];
            return target == callee.Addr ? name : $"{name}_0x{target - callee.Addr:X}";
        }

        private string? DataNote(ulong address)
        {
            foreach (var reference in _image.XRefs.From(address))
            {
                if (reference.Kind != XRefKind.Data) continue;
                if (_callSiteArguments.TryGetValue(address, out var callSite) &&
                    callSite.Arguments.Any(argument => argument.String?.Addr == reference.Dst))
                    continue;
                if (_image.Describe(reference.Dst) is { } description) return description;
            }
            return null;
        }

        private static bool IsFrameInsn(string mnemonic, List<string> operands)
        {
            if ((mnemonic is "stp" or "ldp") && operands.Count >= 3 && operands[0] == "x29" && operands[1] == "x30" && operands[2].StartsWith("[sp")) return true;
            if (mnemonic == "mov" && operands.Count == 2 && operands[0] == "x29" && operands[1] == "sp") return true;
            if (mnemonic == "add" && operands.Count == 3 && operands[0] == "x29" && operands[1] == "sp") return true;
            if ((mnemonic is "sub" or "add") && operands.Count == 3 && operands[0] == "sp" && operands[1] == "sp") return true;
            return false;
        }

        private static (List<int> Reads, List<(int Reg, bool Wide)> Writes) RegUse(Instruction instruction)
        {
            var reads = new List<int>();
            var writes = new List<(int, bool)>();
            var operands = Split(instruction.OpStr);
            bool dest = instruction.Mnemonic is "mov" or "movz" or "movn" or "movk" or "mvn" or "add" or "sub" or "mul" or "and" or "orr"
                or "eor" or "lsl" or "lsr" or "asr" or "sdiv" or "udiv" or "neg" or "cset" or "csel" or "adrp" or "adr"
                || instruction.Mnemonic.StartsWith("ldr", StringComparison.Ordinal) || instruction.Mnemonic is "ldp" or "subs";
            for (int k = 0; k < operands.Count; k++)
            {
                foreach (var (reg, wide) in RegsIn(operands[k]))
                {
                    bool isDest = dest && (k == 0 || (instruction.Mnemonic == "ldp" && k == 1)) && !operands[k].StartsWith('[');
                    if (isDest) writes.Add((reg, wide)); else reads.Add(reg);
                }
            }
            if (instruction.Mnemonic is "bl" or "blr") writes.Add((0, true));
            return (reads, writes);
        }

        private static IEnumerable<(int, bool)> RegsIn(string operand)
        {
            foreach (var token in operand.Split(new[] { ' ', ',', '[', ']', '!', '#' }, StringSplitOptions.RemoveEmptyEntries))
                if ((token[0] == 'x' || token[0] == 'w') && token.Length > 1 && token.Length <= 3 && int.TryParse(token.AsSpan(1), out int registerIndex) && registerIndex <= 30)
                    yield return (registerIndex, token[0] == 'x');
        }

        private static string RegName(string register) =>
            register is "sp" or "wsp" ? "sp" : IsZeroReg(register) ? "0" : "x" + register[1..];

        private static string ReadReg(string register, bool exact)
        {
            if (register is "sp" or "wsp") return "sp";
            if (IsZeroReg(register)) return "0";
            return register[0] == 'w' && exact ? $"(uint32_t)x{register[1..]}" : $"x{register[1..]}";
        }

        private static string Operand(string operand, bool exact)
        {
            if (operand.StartsWith('#')) return operand[1..];
            return ReadReg(operand, exact);
        }

        private static string? Shifted(string value, string shift)
        {
            var parts = shift.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) return value;
            string amount = parts.Length > 1 ? parts[1].TrimStart('#') : "0";
            return parts[0] switch
            {
                "lsl" => $"({value} << {amount})",
                "lsr" => $"({value} >> {amount})",
                "asr" => $"((int64_t){value} >> {amount})",
                "sxtw" => $"(int64_t)(int32_t){value}",
                "uxtw" => $"(uint32_t){value}",
                _ => null,
            };
        }

        private static int ParseShift(string text) =>
            int.TryParse(text.Replace("lsl", "").Replace("#", "").Trim(), out int shiftValue) ? shiftValue : 0;

        private static ulong? Target(string operand) =>
            operand.StartsWith("#0x", StringComparison.Ordinal) && ulong.TryParse(operand.AsSpan(3), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var parsedValue) ? parsedValue : null;

        private static bool IsImm(string operand) => operand.StartsWith('#');
        private static bool IsWide(string register) => !register.StartsWith('w');
        private static bool IsZeroReg(string register) => register is "xzr" or "wzr";
        private static bool IsGpr(string register) => register.Length >= 2 && (register[0] is 'x' or 'w') && (char.IsDigit(register[1]) || IsZeroReg(register));
        private static bool IsZero(string text) => text is "0" or "0x0";

        private static uint Word(Instruction instruction) => instruction.Bytes.Length == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(instruction.Bytes) : 0;

        private static List<string> Split(string operandText)
        {
            var list = new List<string>();
            int depth = 0, start = 0;
            for (int k = 0; k < operandText.Length; k++)
            {
                if (operandText[k] == '[') depth++;
                else if (operandText[k] == ']') depth--;
                else if (operandText[k] == ',' && depth == 0)
                {
                    list.Add(operandText[start..k].Trim());
                    start = k + 1;
                }
            }
            string last = operandText[start..].Trim();
            if (last.Length > 0) list.Add(last);
            return list;
        }
    }
}
