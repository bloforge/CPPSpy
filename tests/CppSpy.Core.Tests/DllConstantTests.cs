using AsmResolver.PE.DotNet.Metadata.Tables;
using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Tests;

public class DllConstantTests
{
    [Theory]
    [InlineData(true, ElementType.Boolean, new byte[] { 0x01 })]
    [InlineData(false, ElementType.Boolean, new byte[] { 0x00 })]
    [InlineData((sbyte)-1, ElementType.I1, new byte[] { 0xFF })]
    [InlineData((byte)0xAB, ElementType.U1, new byte[] { 0xAB })]
    [InlineData((short)-2, ElementType.I2, new byte[] { 0xFE, 0xFF })]
    [InlineData((ushort)0x1234, ElementType.U2, new byte[] { 0x34, 0x12 })]
    [InlineData('A', ElementType.Char, new byte[] { 0x41, 0x00 })]
    [InlineData(0x01020304, ElementType.I4, new byte[] { 0x04, 0x03, 0x02, 0x01 })]
    [InlineData(0x80000000u, ElementType.U4, new byte[] { 0x00, 0x00, 0x00, 0x80 })]
    [InlineData(-2L, ElementType.I8, new byte[] { 0xFE, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF })]
    [InlineData(0x0102030405060708UL, ElementType.U8, new byte[] { 0x08, 0x07, 0x06, 0x05, 0x04, 0x03, 0x02, 0x01 })]
    [InlineData(1.0f, ElementType.R4, new byte[] { 0x00, 0x00, 0x80, 0x3F })]
    [InlineData(1.0d, ElementType.R8, new byte[] { 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0xF0, 0x3F })]
    public void EncodesPrimitiveValuesAsLittleEndianConstants(object value, ElementType type, byte[] expected)
    {
        var constant = DllConstants.FromValue(value);

        Assert.NotNull(constant);
        Assert.Equal(type, constant.Type);
        Assert.Equal(expected, constant.Value!.Data);
    }

    [Fact]
    public void EncodesStringsAsUtf16()
    {
        var constant = DllConstants.FromValue("Hi");

        Assert.NotNull(constant);
        Assert.Equal(ElementType.String, constant.Type);
        Assert.Equal(new byte[] { 0x48, 0x00, 0x69, 0x00 }, constant.Value!.Data);
    }

    [Fact]
    public void LeavesNullAndUnsupportedValuesWithoutConstant()
    {
        Assert.Null(DllConstants.FromValue(null));
        Assert.Null(DllConstants.FromValue(new object()));
    }
}
