using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64OperandCountTests
{
    public static TheoryData<string, string> Extra => new()
    {
        { "tst wzr, #64, w0, w30", "tst expects 2 to 3 operands, got 4" },
        { "sxtw x1, w0, w30, #4", "sxtw expects 2 operand(s), got 4" },
        { "mul x30, x1, sp, v4.s[1]", "mul expects 3 operand(s), got 4" },
        { "cset wzr, eq, h3", "cset expects 2 operand(s), got 3" },
        { "movk w30, #12, lsl #16, v0.4s", "movk expects 2 to 3 operands, got 4" },
        { "orr x30, x1, #4095, v2.2d", "orr with an immediate takes 3 operands, got 4" },
        { "udiv x0, x1", "udiv expects 3 operand(s), got 2" },
        { "mvn x0", "mvn expects 2 to 3 operands, got 1" },
        { "tst w0, #1, w2", "tst with an immediate takes 2 operands, got 3" },
        { "ret x0, x1", "ret expects 0 to 1 operands, got 2" },
        { "ldp x0, x1, [sp], #8, #8", "ldp expects 3 to 4 operands, got 5" },
        { "ldr x0", "ldr expects 2 to 3 operands, got 1" },
    };

    [Theory]
    [MemberData(nameof(Extra))]
    public void RefusesAnOperandCountItDoesNotTake(string text, string message)
    {
        var assembled = Arm64Assembler.Assemble(text, 0x1000);
        Assert.False(assembled.IsOk);
        Assert.Contains(message, assembled.Error);
    }
}
