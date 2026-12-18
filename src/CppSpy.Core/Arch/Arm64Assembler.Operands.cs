namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static void RequireOperandCount(string mnemonic, List<string> operands)
    {
        var (min, max) = OperandCount(mnemonic);
        if (min < 0 || (operands.Count >= min && operands.Count <= max)) return;
        string expected = min == max ? $"{min} operand(s)" : $"{min} to {max} operands";
        throw new AsmException($"{mnemonic} expects {expected}, got {operands.Count}");
    }

    private static (int Min, int Max) OperandCount(string mnemonic) => mnemonic switch
    {
        "nop" => (0, 0),
        "ret" or "dmb" or "dsb" or "isb" or "bti" => (0, 1),
        "paciasp" or "autiasp" or "pacibsp" or "autibsp" => (0, 0),
        "br" or "blr" or "svc" or "brk" or "b" or "bl" or "hint" or "udf" => (1, 1),
        "cbz" or "cbnz" or "adrp" or "adr" or "cset" or "csetm" or "sxtw" or "sxtb" or "sxth" or "uxtb" or "uxth" => (2, 2),
        "clz" or "rbit" or "rev" or "rev16" or "rev32" or "mov" or "mrs" or "msr" or "dup" or "ins" or "xtn" or "xtn2" => (2, 2),
        "fmov" or "fneg" or "fabs" or "fsqrt" or "frintn" or "frintp" or "frintm" or "frintz" or "frinta" or "frintx" or "frinti" => (2, 2),
        "fcvt" or "fcmp" or "fcmpe" or "scvtf" or "ucvtf" or "fcvtzs" or "fcvtzu" or "fcvtms" or "fcvtmu" or "fcvtps" or "fcvtpu" or "fcvtns" or "fcvtnu" or "fcvtas" or "fcvtau" => (2, 2),
        "tbz" or "tbnz" or "madd" or "msub" or "csel" or "csinc" or "csinv" or "csneg" or "fccmp" or "fccmpe" or "fcsel" or "fmadd" or "fmsub" or "fnmadd" or "fnmsub" => (3, 4),
        "movz" or "movk" or "movn" or "mvn" or "neg" or "negs" or "umov" or "cmp" or "cmn" or "tst" or "movi" or "mvni" or "faddp" => (2, 3),
        "add" or "sub" or "adds" or "subs" or "and" or "orr" or "eor" or "ands" or "bic" or "bics" or "orn" or "eon" => (3, 4),
        "mul" or "udiv" or "sdiv" or "lsl" or "lsr" or "asr" or "ror" or "cinc" or "cinv" or "cneg" or "fadd" or "fsub" or "fmul" or "fdiv" or "fnmul" or "fmax" or "fmin" or "fmaxnm" or "fminnm" or "fabd" or "mneg" or "smull" or "umull" or "smulh" or "umulh" => (3, 3),
        "ubfx" or "sbfx" or "bfi" or "bfxil" or "ubfiz" or "sbfiz" or "extr" or "ccmp" or "ccmn" or "smaddl" or "umaddl" or "smsubl" or "umsubl" or "ext" => (4, 4),
        "ldp" or "stp" or "ldpsw" => (3, 4),
        "ldr" or "str" or "ldrb" or "strb" or "ldrh" or "strh" or "ldur" or "stur" or "ldurb" or "sturb" or "ldurh" or "sturh" or "ldrsw" or "ldrsb" or "ldrsh" or "ldursw" or "ldursb" or "ldursh" => (2, 3),
        "cmeq" or "cmgt" or "cmge" or "cmlt" or "cmle" or "cmhi" or "cmhs" or "cmtst" or "sshl" or "ushl" or "shl" or "sshr" or "ushr" => (3, 3),
        "rev64" or "cnt" or "uaddlv" => (2, 2),
        "ld1" or "st1" => (2, 3),
        "fmla" or "fmls" or "zip1" or "zip2" or "uzp1" or "uzp2" or "trn1" or "trn2" or "bsl" or "bit" or "bif" => (3, 3),
        _ => mnemonic.StartsWith("b.", StringComparison.Ordinal) ? (1, 1) : (-1, -1),
    };
}
