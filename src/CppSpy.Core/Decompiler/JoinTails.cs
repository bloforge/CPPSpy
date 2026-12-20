namespace CppSpy.Core.Decompiler;

internal static class JoinTails
{
    public static bool FallsTo(Block block, Block stop) =>
        block.Term is Jump { Target: var next } && next == stop
        && block.Stmts.Count <= 5 && block.Phis.Count == 0 && block.Unwind is null && block.Handler == HandlerKind.None;
}
