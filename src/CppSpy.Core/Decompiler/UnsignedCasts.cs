namespace CppSpy.Core.Decompiler;

internal static class UnsignedCasts
{
    public static bool NeedsOperandCast(BinOp op, bool isShiftCount) =>
        op is BinOp.UDiv || (op is BinOp.LShr && !isShiftCount);
}
