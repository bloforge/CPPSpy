using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class SingleWordTests
{
    [Theory]
    [InlineData(Et.Boolean, "true", 0x52800020u)]
    [InlineData(Et.Boolean, "off", 0x52800000u)]
    [InlineData(Et.I4, "5", 0x528000A0u)]
    [InlineData(Et.I4, "0x10", 0x52800200u)]
    [InlineData(Et.I4, "-1", 0x12800000u)]
    [InlineData(Et.I8, "-1", 0x92800000u)]
    [InlineData(Et.R4, "1", 0x1E2E1000u)]
    [InlineData(Et.R8, "1.0", 0x1E6E1000u)]
    [InlineData(Et.Void, "", 0xD503201Fu)]
    [InlineData(Et.Class, "null", 0xAA1F03E0u)]
    public void EncodesOneInstructionReturn(byte code, string value, uint expected)
    {
        var word = HookBuilder.SingleWord(code, value, null, "T", isStruct: false);
        Assert.True(word.IsOk, word.Error);
        Assert.Equal(expected, word.Value);
    }

    [Theory]
    [InlineData(Et.I4, "70000")]
    [InlineData(Et.U1, "300")]
    [InlineData(Et.R4, "0.3")]
    [InlineData(Et.Boolean, "maybe")]
    [InlineData(Et.Void, "1")]
    [InlineData(Et.Class, "5")]
    public void RefusesValuesThatDoNotFit(byte code, string value)
    {
        Assert.False(HookBuilder.SingleWord(code, value, null, "T", isStruct: false).IsOk);
    }

    [Fact]
    public void RefusesStructs()
    {
        Assert.False(HookBuilder.SingleWord(Et.ValueType, "null", null, "Vector3", isStruct: true).IsOk);
    }

    [Fact]
    public void UsesEnumMemberValue()
    {
        var word = HookBuilder.SingleWord(Et.I4, "Idle", 3, "State", isStruct: false);
        Assert.Equal(0x52800060u, word.Value);
    }
}
