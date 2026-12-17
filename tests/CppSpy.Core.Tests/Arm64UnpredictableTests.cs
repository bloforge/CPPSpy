using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64UnpredictableTests
{
    public static TheoryData<string> Refused => new()
    {
        "ldpsw d1, d1, [x0, #16]!",
        "ldpsw x1, x1, [x0]",
        "ldp x1, x1, [x0]",
        "ldp d1, d1, [sp]",
        "ldr x1, [x1, #8]!",
        "ldr x1, [x1], #8",
        "str x2, [x2], #8",
        "ldr w1, [x1], #4",
        "stp x3, x4, [x3, #16]!",
        "ldp x5, x6, [x6], #16",
        "ldp x5, x6, [x5, #16]!",
        "ldr x0, [x0, x1, lsl #3]!",
    };

    public static TheoryData<string> Accepted => new()
    {
        "ldr x1, [x1, #8]",
        "str x2, [x2]",
        "ldr x30, [sp], #16",
        "stp x29, x30, [sp, #-16]!",
        "ldp x1, x2, [x1, #16]",
        "ldp xzr, x1, [x0]",
        "stp xzr, xzr, [sp]",
        "stp x1, x1, [x0]",
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void RefusesAnUnpredictableLoadOrStore(string text)
    {
        var assembled = Arm64Assembler.Assemble(text, 0x1000);
        Assert.False(assembled.IsOk);
        Assert.False(string.IsNullOrWhiteSpace(assembled.Error));
    }

    [Theory]
    [MemberData(nameof(Accepted))]
    public void KeepsTheLoadsAndStoresThatAreDefined(string text)
    {
        var assembled = Arm64Assembler.Assemble(text, 0x1000);
        Assert.True(assembled.IsOk, assembled.Error);
    }
}
