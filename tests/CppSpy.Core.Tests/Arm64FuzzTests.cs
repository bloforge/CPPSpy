using System.Text.RegularExpressions;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64FuzzTests
{
    private const ulong Pc = 0x2000000;
    private const int Lines = 120_000;
    private static readonly Regex RegisterName = new(@"\b([wxsdqhb]\d+|sp|wsp|v\d+|xzr|wzr)\b", RegexOptions.Compiled);

    private static readonly string[] Registers =
        ["w0", "x1", "w30", "x30", "sp", "wsp", "xzr", "wzr", "s0", "d1", "q2", "h3", "b4", "v0.4s", "v1.2s", "v2.2d", "v3.16b", "v4.s[1]"];
    private static readonly string[] Immediates =
        ["#0", "#1", "#4", "#8", "#12", "#63", "#64", "#255", "#256", "#-1", "#-256", "#4095", "#4096", "#65535", "#65536", "#1.0", "#0.1", "#0x10000000000"];
    private static readonly string[] Tails =
        ["lsl #2", "lsl #12", "lsl #16", "lsr #3", "asr #31", "ror #7", "sxtw", "sxtw #2", "uxtw #3", "sxtx", "uxtb #4", "eq"];
    private static readonly string[] Memory =
        ["[x0]", "[sp]", "[x0, #8]", "[x0, #-8]", "[x0, #3]", "[x0, #16]!", "[x0, x1]", "[x0, x1, lsl #3]", "[x0, w1, sxtw #2]", "[x0, w1, uxtw]", "[w0]", "[x0], #16", "[x0, #32760]", "[xzr, #8]"];
    private static readonly string[] Mnemonics =
        ("mov add sub adds subs cmp cmn and orr eor ands tst bic orn eon mvn neg mul madd msub mneg smull umull smulh umulh sdiv udiv lsl lsr asr ror extr bfi bfxil ubfx sbfx ubfiz sbfiz sxtb sxth sxtw uxtb uxth clz rbit rev rev16 rev32 csel csinc cset cinc cneg cinv ccmp ccmn ldr str ldrb strb ldrh strh ldrsb ldrsh ldrsw ldur stur ldp stp ldpsw fmov fadd fsub fmul fdiv fneg fabs fsqrt fcmp fcsel fcvt fcvtzs fcvtzu scvtf ucvtf fmadd fmin fmax frintm movz movk movn movi dup ins faddp").Split(' ');

    [Fact]
    public void AcceptedLinesKeepTheirRegistersAndNeverBecomeRawWords()
    {
        var random = new Random(7);
        var problems = new List<string>();
        int accepted = 0;
        for (int n = 0; n < Lines; n++)
        {
            string text = RandomLine(random);
            var assembled = Arm64Assembler.Assemble(text, Pc);
            if (!assembled.IsOk) continue;
            accepted++;
            var decoded = Arm64Disassembler.Disassemble(assembled.Value!, Pc);
            string back = string.Join(" ; ", decoded.Select(instruction => $"{instruction.Mnemonic} {instruction.OpStr}".Trim()));
            if (decoded.Count != 1 || decoded[0].Mnemonic == ".word" || !Names(text).SequenceEqual(Names(back)))
                problems.Add($"'{text}' became '{back}'");
        }
        Assert.True(accepted > Lines / 10, $"only {accepted} of {Lines} lines were accepted");
        Assert.True(problems.Count == 0, $"{problems.Count} of {accepted} accepted lines changed meaning, first: {string.Join(" | ", problems.Take(10))}");
    }

    private static readonly string[] Seeds =
    [
        "add x0, x1, #8", "adds w2, w3, w4, lsl #2", "sub sp, sp, #16", "cmp x8, w12, sxtw", "cmn w1, #5",
        "and w0, w1, #0xff", "orr x0, xzr, #0x5555555555555555", "eor w1, w8, #0xffffff80", "tst x2, #0xff00",
        "mov x0, sp", "mov w1, #4096", "movz x2, #1, lsl #16", "movk w3, #7", "movn x4, #0",
        "ldr x0, [x1, #8]", "ldr w2, [x3, x4, lsl #2]", "str d0, [sp, #16]", "ldur q1, [x2, #-4]",
        "stp x29, x30, [sp, #-16]!", "ldp x1, x2, [x3], #16", "ldrsw x5, [x6, #4]", "ldr s0, #0x1010",
        "fmov d0, #1.5", "fmov w1, s2", "fadd d1, d2, d3", "fcmp s0, #0.0", "fcsel s1, s2, s3, lt",
        "fcvtzs w0, d1", "scvtf s2, x3", "fmadd d0, d1, d2, d3", "fneg s4, s5",
        "lsl x0, x1, #12", "ubfx w2, w3, #4, #8", "bfi x4, x5, #8, #16", "extr w0, w1, w2, #7",
        "sxtb w0, w1", "uxth x2, w3", "bic w0, w1, w2, lsr #3", "cinc x0, x1, ne", "ccmp w0, #1, #4, eq",
        "clz x0, x1", "rev w2, w3", "mneg w0, w1, w2", "smull x0, w1, w2", "umaddl x0, w1, w2, x3",
        "madd x0, x1, x2, x3", "udiv w0, w1, w2", "csel x0, x1, x2, ge", "neg w0, w1, asr #2",
        "dmb ish", "isb", "hint #34", "mrs x0, tpidr_el0", "msr nzcv, x1",
        "movi v0.4s, #0x20, lsl #8", "dup v1.2d, x2", "ins v3.s[1], v4.s[0]", "faddp s2, v3.2s",
        "fmul v0.4s, v1.4s, v2.4s", "fmla v3.2d, v4.2d, v5.d[1]", "mov v8.16b, v9.16b", "ext v0.16b, v1.16b, v2.16b, #8",
    ];

    private static string RandomLine(Random random)
    {
        string Operand() => random.Next(4) switch
        {
            0 => (random.Next(2) == 0 ? "x" : "w") + random.Next(31),
            1 => Registers[random.Next(Registers.Length)],
            2 => Immediates[random.Next(Immediates.Length)],
            _ => random.Next(2) == 0 ? Tails[random.Next(Tails.Length)] : Memory[random.Next(Memory.Length)],
        };
        var parts = Seeds[random.Next(Seeds.Length)].Split(' ', 2);
        string mnemonic = random.Next(12) == 0 ? Mnemonics[random.Next(Mnemonics.Length)] : parts[0];
        var operands = parts.Length > 1 ? parts[1].Split(", ").ToList() : [];
        for (int i = 0; i < operands.Count; i++)
            if (random.Next(3) == 0) operands[i] = Operand();
        if (random.Next(8) == 0) operands.Insert(random.Next(operands.Count + 1), Operand());
        else if (random.Next(10) == 0 && operands.Count > 0) operands.RemoveAt(random.Next(operands.Count));
        return operands.Count == 0 ? mnemonic : mnemonic + " " + string.Join(", ", operands);
    }

    private static List<string> Names(string text) =>
        RegisterName.Matches(text).Select(match => match.Value).Where(name => name is not ("xzr" or "wzr")).Distinct().Order(StringComparer.Ordinal).ToList();
}
