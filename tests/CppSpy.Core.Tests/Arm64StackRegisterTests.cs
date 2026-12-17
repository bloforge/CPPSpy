using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64StackRegisterTests
{
    public static TheoryData<string> Refused => new()
    {
        "neg x1, sp",
        "cmp xzr, #64",
        "cmp wzr, #64",
        "str w30, [xzr, #8]",
        "ldr x0, [xzr]",
        "movz sp, #65535",
        "lsr x1, sp, #12",
        "sdiv wsp, wzr, w30",
        "add xzr, x1, #1",
        "add x0, xzr, #1",
        "add x0, xzr, x1, uxtx",
        "subs sp, x1, x2",
        "adds sp, x0, #1",
        "and xzr, x1, #1",
        "orr wzr, w1, #1",
        "ands sp, x1, #1",
        "tst sp, #1",
        "ret sp",
        "br sp",
        "blr wsp",
        "adr sp, #0x1010",
        "cbz sp, #0x1010",
        "tbz sp, #1, #0x1010",
        "csel x0, sp, x1, eq",
        "cset sp, eq",
        "madd x0, sp, x1, x2",
        "mul x0, sp, x1",
        "udiv x0, x1, sp",
        "ubfx x0, sp, #1, #2",
        "sxtw x0, wsp",
        "mvn sp, x1",
        "mov sp, xzr",
        "mov xzr, sp",
        "mov wzr, #0x55555555",
        "ldr sp, [x0]",
        "ldp x0, x1, [xzr]",
        "ccmp sp, #1, #0, eq",
        "add x0, x1, sp",
    };

    public static TheoryData<string> Accepted => new()
    {
        "add x0, sp, x1",
        "cmp sp, x1",
        "mov x0, sp",
        "mov sp, x0",
        "adds x0, sp, #1",
        "add sp, sp, #16",
        "cmp wzr, w1",
        "str wzr, [sp, #8]",
        "ldr xzr, [x0]",
        "and sp, x0, #0xfffffff0",
        "csel xzr, xzr, x1, eq",
        "movz xzr, #1",
    };

    [Theory]
    [MemberData(nameof(Refused))]
    public void RefusesAStackOrZeroRegisterUsedForTheWrongMeaning(string text)
    {
        var assembled = Arm64Assembler.Assemble(text, 0x1000);
        Assert.False(assembled.IsOk);
        Assert.False(string.IsNullOrWhiteSpace(assembled.Error));
    }

    [Theory]
    [MemberData(nameof(Accepted))]
    public void KeepsTheFormsThatUseBothMeanings(string text)
    {
        var assembled = Arm64Assembler.Assemble(text, 0x1000);
        Assert.True(assembled.IsOk, assembled.Error);
    }
}
