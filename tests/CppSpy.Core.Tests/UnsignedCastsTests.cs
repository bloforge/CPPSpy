using CppSpy.Core.Decompiler;

namespace CppSpy.Core.Tests;

public class UnsignedCastsTests
{
    [Theory]
    [InlineData(BinOp.LShr, false, true)]
    [InlineData(BinOp.LShr, true, false)]
    [InlineData(BinOp.UDiv, false, true)]
    [InlineData(BinOp.UDiv, true, true)]
    [InlineData(BinOp.AShr, true, false)]
    [InlineData(BinOp.Shl, true, false)]
    [InlineData(BinOp.Add, false, false)]
    public void CastsOnlyTheValueOfAnUnsignedShift(BinOp op, bool isShiftCount, bool expected) =>
        Assert.Equal(expected, UnsignedCasts.NeedsOperandCast(op, isShiftCount));
}
