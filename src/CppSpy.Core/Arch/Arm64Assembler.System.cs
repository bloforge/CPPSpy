namespace CppSpy.Core.Arch;

public static partial class Arm64Assembler
{
    private static uint? SystemEncoding(string mnemonic, List<string> operands)
    {
        switch (mnemonic)
        {
            case "dmb" or "dsb":
                if (operands.Count > 1) throw new AsmException($"{mnemonic} takes one barrier option, such as ish or sy");
                return (mnemonic == "dmb" ? 0xD50330BFu : 0xD503309Fu) | BarrierOption(operands.Count == 0 ? "sy" : operands[0]) << 8;
            case "isb":
                if (operands.Count > 1 || (operands.Count == 1 && !operands[0].Equals("sy", StringComparison.OrdinalIgnoreCase)))
                    throw new AsmException("isb takes no option or sy");
                return 0xD5033FDFu;
            case "hint":
                RequireOperands(mnemonic, operands, 1);
                long hint = ParseImm(operands[0]);
                if (hint is < 0 or > 127) throw new AsmException($"hint {hint} must be 0..127");
                return 0xD503201Fu | (uint)hint << 5;
            case "paciasp" or "autiasp" or "pacibsp" or "autibsp":
                if (operands.Count > 0) throw new AsmException($"{mnemonic} takes no operands");
                return mnemonic switch { "paciasp" => 0xD503233Fu, "autiasp" => 0xD50323BFu, "pacibsp" => 0xD503237Fu, _ => 0xD50323FFu };
            case "bti":
                if (operands.Count == 0) return 0xD503241Fu;
                RequireOperands(mnemonic, operands, 1);
                return operands[0].ToLowerInvariant() switch
                {
                    "c" => 0xD503245Fu,
                    "j" => 0xD503249Fu,
                    "jc" => 0xD50324DFu,
                    _ => throw new AsmException($"bti takes c, j or jc, got {operands[0]}"),
                };
            case "udf":
                RequireOperands(mnemonic, operands, 1);
                long immediate = ParseImm(operands[0]);
                if (immediate is < 0 or > 0xFFFF) throw new AsmException($"immediate {immediate} must be 0..65535");
                return (uint)immediate;
            case "mrs":
                RequireOperands(mnemonic, operands, 2);
                var read = Reg(operands[0]);
                if (read.IsSp || !read.Wide) throw new AsmException("mrs writes an x register");
                return SystemRegisterWord(0xD5300000u, operands[1]) | read.Num;
            case "msr":
                RequireOperands(mnemonic, operands, 2);
                var written = Reg(operands[1]);
                if (written.IsSp || !written.Wide) throw new AsmException("msr reads an x register");
                return SystemRegisterWord(0xD5100000u, operands[0]) | written.Num;
            default:
                return null;
        }
    }

    private static uint BarrierOption(string text) => text.ToLowerInvariant() switch
    {
        "oshld" => 1u,
        "oshst" => 2u,
        "osh" => 3u,
        "nshld" => 5u,
        "nshst" => 6u,
        "nsh" => 7u,
        "ishld" => 9u,
        "ishst" => 10u,
        "ish" => 11u,
        "ld" => 13u,
        "st" => 14u,
        "sy" => 15u,
        _ => throw new AsmException($"unknown barrier option '{text}'; use sy, st, ld, ish, ishst, ishld, nsh, nshst, nshld, osh, oshst or oshld"),
    };

    private static uint SystemRegisterWord(uint direction, string name)
    {
        var (op0, op1, crn, crm, op2) = name.Trim().ToLowerInvariant() switch
        {
            "nzcv" => (3u, 3u, 4u, 2u, 0u),
            "fpcr" => (3u, 3u, 4u, 4u, 0u),
            "fpsr" => (3u, 3u, 4u, 4u, 1u),
            "tpidr_el0" => (3u, 3u, 13u, 0u, 2u),
            "tpidrro_el0" => (3u, 3u, 13u, 0u, 3u),
            "cntvct_el0" => (3u, 3u, 14u, 0u, 2u),
            "cntfrq_el0" => (3u, 3u, 14u, 0u, 0u),
            "ctr_el0" => (3u, 3u, 0u, 0u, 1u),
            "dczid_el0" => (3u, 3u, 0u, 0u, 7u),
            "midr_el1" => (3u, 0u, 0u, 0u, 0u),
            "mpidr_el1" => (3u, 0u, 0u, 0u, 5u),
            _ => throw new AsmException($"unknown system register '{name}'; use nzcv, fpcr, fpsr, tpidr_el0, tpidrro_el0, cntvct_el0, cntfrq_el0, ctr_el0, dczid_el0, midr_el1 or mpidr_el1"),
        };
        return direction | (op0 - 2) << 19 | op1 << 16 | crn << 12 | crm << 8 | op2 << 5;
    }
}
