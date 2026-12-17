using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64InputTests
{
    public static TheoryData<string, uint> Inputs => new()
    {
        { "ret // done", 0xD65F03C0u },
        { "ret//done", 0xD65F03C0u },
        { "RET", 0xD65F03C0u },
        { "  ret   ", 0xD65F03C0u },
        { "nop // padding", 0xD503201Fu },
        { "mov x0, #1 // one", 0xD2800020u },
        { "MOV X0, #1", 0xD2800020u },
        { "mov w0, 1", 0x52800020u },
        { "movz w0, 0x10", 0x52800200u },
        { "add x0, x1, 8", 0x91002020u },
        { "and w0, w0, 1", 0x12000000u },
    };

    [Theory]
    [MemberData(nameof(Inputs))]
    public void AcceptsWhatPeopleType(string text, uint expected)
    {
        var assembled = Arm64Assembler.Assemble(text, 0x1000);
        Assert.True(assembled.IsOk, assembled.Error);
        Assert.Equal(expected, BinaryPrimitives.ReadUInt32LittleEndian(assembled.Value!));
    }

    [Fact]
    public void CommentOnlyLinesAssembleNothing()
    {
        var assembled = Arm64Assembler.Assemble("// nothing here", 0x1000);
        Assert.False(assembled.IsOk);
        Assert.Equal("nothing to assemble", assembled.Error);
    }
}
