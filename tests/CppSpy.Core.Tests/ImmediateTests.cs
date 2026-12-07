using System.Buffers.Binary;
using CppSpy.Core.Arch;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class ImmediateTests
{
    [Theory]
    [InlineData(0x52A00020u, "movz w0, #0x1, lsl #16")]
    [InlineData(0x52B00000u, "movz w0, #0x8000, lsl #16")]
    [InlineData(0x12A00020u, "movn w0, #0x1, lsl #16")]
    [InlineData(0x12B00000u, "movn w0, #0x8000, lsl #16")]
    [InlineData(0xD2C00020u, "movz x0, #0x1, lsl #32")]
    [InlineData(0x129FFFE0u, "movn w0, #0xffff")]
    public void CapstoneDecodesTheEncodedMove(uint word, string expected)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, word);
        var decoded = Arm64Disassembler.Disassemble(bytes, 0);
        Assert.Single(decoded);
        Assert.Equal(expected, $"{decoded[0].Mnemonic} {decoded[0].OpStr}");
    }

    [Theory]
    [InlineData(0x1E2703E0u, "fmov s0, wzr")]
    [InlineData(0x9E6703E1u, "fmov d1, xzr")]
    public void CapstoneDecodesTheFloatZeroMove(uint word, string expected)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(bytes, word);
        var decoded = Arm64Disassembler.Disassemble(bytes, 0);
        Assert.Single(decoded);
        Assert.Equal(expected, $"{decoded[0].Mnemonic} {decoded[0].OpStr}");
    }

    [Theory]
    [InlineData(0L, false, 0x52800000u)]
    [InlineData(5L, false, 0x528000A0u)]
    [InlineData(0x10000L, false, 0x52A00020u)]
    [InlineData(0x80000000L, false, 0x52B00000u)]
    [InlineData(-1L, false, 0x12800000u)]
    [InlineData(-65536L, false, 0x129FFFE0u)]
    [InlineData(-65537L, false, 0x12A00020u)]
    [InlineData(-2147483648L, false, 0x52B00000u)]
    [InlineData(2147483647L, false, 0x12B00000u)]
    [InlineData(4294967295L, false, 0x12800000u)]
    [InlineData(0x100000000L, true, 0xD2C00020u)]
    [InlineData(0x1000000000000L, true, 0xD2E00020u)]
    [InlineData(-1L, true, 0x92800000u)]
    [InlineData(-4294967297L, true, 0x92C00020u)]
    public void EncodesValuesWithOneNonZeroPart(long value, bool wide, uint expected) =>
        Assert.Equal<uint?>(expected, HookBuilder.SingleMove(value, wide, 0));

    [Fact]
    public void PlacesValueInGivenRegister() => Assert.Equal<uint?>(0x52A00025u, HookBuilder.SingleMove(0x10000, false, 5));

    [Theory]
    [InlineData(0x10001L, false)]
    [InlineData(0x12345678L, false)]
    [InlineData(-65538L, false)]
    [InlineData(0x100000000L, false)]
    [InlineData(0x100010000L, true)]
    public void RefusesValuesWithTwoNonZeroParts(long value, bool wide) => Assert.Null(HookBuilder.SingleMove(value, wide, 0));

    [Theory]
    [InlineData(false, 0u, 0x1E2703E0u)]
    [InlineData(false, 3u, 0x1E2703E3u)]
    [InlineData(true, 0u, 0x9E6703E0u)]
    [InlineData(true, 1u, 0x9E6703E1u)]
    public void FloatZeroMovesWzrOrXzrIntoFloatRegister(bool isDouble, uint register, uint expected) =>
        Assert.Equal(expected, HookBuilder.FloatZero(isDouble, register));

    [Fact]
    public void CallReplacementReturnsFloatZero()
    {
        var single = HookBuilder.SingleWord(Et.R4, "0", null, "Single", isStruct: false);
        Assert.True(single.IsOk, single.Error);
        Assert.Equal(0x1E2703E0u, single.Value);
        var doubleWord = HookBuilder.SingleWord(Et.R8, "0.0", null, "Double", isStruct: false);
        Assert.True(doubleWord.IsOk, doubleWord.Error);
        Assert.Equal(0x9E6703E0u, doubleWord.Value);
    }

    [Fact]
    public void CallReplacementAcceptsOnePartIntegers()
    {
        var word = HookBuilder.SingleWord(Et.U4, "0x10000", null, "UInt32", isStruct: false);
        Assert.True(word.IsOk, word.Error);
        Assert.Equal(0x52A00020u, word.Value);
    }

    [Fact]
    public void CallReplacementStillRefusesTwoPartIntegers()
    {
        Assert.False(HookBuilder.SingleWord(Et.I4, "70000", null, "Int32", isStruct: false).IsOk);
    }

    [Fact]
    public void LocksFloatFieldToZeroWithFmov()
    {
        var encoder = FieldLock.ReadEncoder(Et.R4, "0");
        Assert.True(encoder.IsOk, encoder.Error);
        Assert.Equal<uint?>(0x1E2703E3u, encoder.Value!(new FieldLock.Accessed(0x10, 2, false, true, 3, false)));
    }

    [Fact]
    public void LocksDoubleFieldToZeroWithFmov()
    {
        var encoder = FieldLock.ReadEncoder(Et.R8, "0");
        Assert.True(encoder.IsOk, encoder.Error);
        Assert.Equal<uint?>(0x9E6703E1u, encoder.Value!(new FieldLock.Accessed(0x10, 3, false, true, 1, true)));
    }

    [Fact]
    public void FloatZeroLockSkipsIntegerLoadsAndWrongSizeLoads()
    {
        var encoder = FieldLock.ReadEncoder(Et.R4, "0");
        Assert.True(encoder.IsOk, encoder.Error);
        Assert.Null(encoder.Value!(new FieldLock.Accessed(0x10, 2, false, false, 3, false)));
        Assert.Null(encoder.Value!(new FieldLock.Accessed(0x10, 3, false, true, 3, true)));
    }

    [Fact]
    public void LocksIntegerFieldToOnePartValue()
    {
        var encoder = FieldLock.ReadEncoder(Et.I4, "65536");
        Assert.True(encoder.IsOk, encoder.Error);
        Assert.Equal<uint?>(0x52A00020u, encoder.Value!(new FieldLock.Accessed(0x10, 2, false, false, 0, false)));
    }

    [Fact]
    public void LocksIntegerFieldToNegativeOnePartValue()
    {
        var encoder = FieldLock.ReadEncoder(Et.I4, "-65537");
        Assert.True(encoder.IsOk, encoder.Error);
        Assert.Equal<uint?>(0x12A00020u, encoder.Value!(new FieldLock.Accessed(0x10, 2, false, false, 0, false)));
    }

    [Fact]
    public void LocksIntMinValueAndUIntMaxValue()
    {
        var minimum = FieldLock.ReadEncoder(Et.I4, "-2147483648");
        Assert.True(minimum.IsOk, minimum.Error);
        Assert.Equal<uint?>(0x52B00000u, minimum.Value!(new FieldLock.Accessed(0x10, 2, false, false, 0, false)));
        var maximum = FieldLock.ReadEncoder(Et.U4, "4294967295");
        Assert.True(maximum.IsOk, maximum.Error);
        Assert.Equal<uint?>(0x12800000u, maximum.Value!(new FieldLock.Accessed(0x10, 2, false, false, 0, false)));
    }

    [Fact]
    public void LocksLongFieldToValueThatNeedsSixtyFourBits()
    {
        var encoder = FieldLock.ReadEncoder(Et.I8, "4294967296");
        Assert.True(encoder.IsOk, encoder.Error);
        Assert.Null(encoder.Value!(new FieldLock.Accessed(0x10, 2, false, false, 2, false)));
        Assert.Equal<uint?>(0xD2C00022u, encoder.Value!(new FieldLock.Accessed(0x10, 3, false, false, 2, true)));
    }

    [Theory]
    [InlineData(Et.I4, "65537")]
    [InlineData(Et.I4, "305419896")]
    [InlineData(Et.I4, "2147483648")]
    [InlineData(Et.I8, "4294967297")]
    [InlineData(Et.R4, "0.3")]
    public void RefusesLockValuesOneInstructionCannotLoad(byte code, string value) => Assert.False(FieldLock.ReadEncoder(code, value).IsOk);

    [Fact]
    public void LocksBooleanAndNullFieldsWithMovz()
    {
        var truth = FieldLock.ReadEncoder(Et.Boolean, "true");
        Assert.True(truth.IsOk, truth.Error);
        Assert.Equal<uint?>(0x52800021u, truth.Value!(new FieldLock.Accessed(0x10, 2, false, false, 1, false)));
        var none = FieldLock.ReadEncoder(Et.Class, "null");
        Assert.True(none.IsOk, none.Error);
        Assert.Equal<uint?>(0x52800001u, none.Value!(new FieldLock.Accessed(0x10, 2, false, false, 1, false)));
    }
}
