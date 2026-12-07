using System.Buffers.Binary;
using CppSpy.Core.Arch;

namespace CppSpy.Core.Tests;

public class Arm64AssemblerTests
{
    public static TheoryData<string, uint> LoadStoreWords => new()
    {
        { "ldr x0, [x1, #8]", 0xF9400420u },
        { "str w2, [sp, #4]", 0xB90007E2u },
        { "ldrh w4, [x5, #6]", 0x79400CA4u },
        { "ldr x30, [sp], #16", 0xF84107FEu },
        { "str x0, [sp, #-16]!", 0xF81F0FE0u },
        { "ldr x1, [x2, #-8]!", 0xF85F8C41u },
        { "ldr w0, [x1], #-4", 0xB85FC420u },
        { "strb w2, [x3], #1", 0x38001462u },
        { "ldur x0, [x1, #-8]", 0xF85F8020u },
        { "stur w1, [x2, #255]", 0xB80FF041u },
        { "ldurb w0, [x1, #3]", 0x38403020u },
        { "sturh w0, [sp, #-1]", 0x781FF3E0u },
    };

    public static TheoryData<string> RefusedLoadStores => new()
    {
        "ldur x0, [x1, #256]",
        "ldur x0, [x1, #-257]",
        "ldur x0, [x1], #8",
        "ldur x0, [x1, #8]!",
        "ldr x0, [x1], #256",
        "ldr x0, [x1], #-257",
        "ldr x0, [x1, #8], #8",
        "ldr x0, [x1], #8, #8",
        "ldr x0, [x1], x2",
        "ldrb x0, [x1]",
        "strh x0, [x1, #2]",
        "ldr x0, [x1, #-8]",
        "ldr x0, [x1, #5]",
    };

    [Theory]
    [MemberData(nameof(LoadStoreWords))]
    public void EncodesLoadStoreForm(string text, uint expected)
    {
        var code = Arm64Assembler.Assemble(text, 0);
        Assert.True(code.IsOk, code.Error);
        Assert.Equal(expected, BinaryPrimitives.ReadUInt32LittleEndian(code.Value!));
    }

    [Theory]
    [MemberData(nameof(LoadStoreWords))]
    public void CapstoneDecodesTheSameInstruction(string text, uint expected)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, expected);
        var decoded = Arm64Disassembler.Disassemble(bytes, 0);
        Assert.Single(decoded);
        Assert.Equal(text[..text.IndexOf(' ')], decoded[0].Mnemonic);

        var reassembled = Arm64Assembler.Assemble($"{decoded[0].Mnemonic} {decoded[0].OpStr}", 0);
        Assert.True(reassembled.IsOk, reassembled.Error);
        Assert.Equal(expected, BinaryPrimitives.ReadUInt32LittleEndian(reassembled.Value!));
    }

    [Theory]
    [MemberData(nameof(RefusedLoadStores))]
    public void RefusesLoadStoreFormsItCannotEncode(string text)
    {
        Assert.False(Arm64Assembler.Assemble(text, 0).IsOk);
    }

    [Fact]
    public void PostIndexIsNotDroppedSilently()
    {
        var postIndex = Arm64Assembler.Assemble("ldr x30, [sp], #16", 0);
        var plain = Arm64Assembler.Assemble("ldr x30, [sp]", 0);
        Assert.True(postIndex.IsOk, postIndex.Error);
        Assert.True(plain.IsOk, plain.Error);
        Assert.NotEqual(plain.Value, postIndex.Value);
    }
}
