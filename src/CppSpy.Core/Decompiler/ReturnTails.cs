namespace CppSpy.Core.Decompiler;

internal static class ReturnTails
{
    public static Block? ExitOf(Block block) =>
        block.Term is Jump { Target: { Term: Return or ThrowStmt, Stmts.Count: 1, Phis.Count: 0, Unwind: null, Handler: HandlerKind.None } exit }
        && block.Stmts.Count <= 5 && block.Phis.Count == 0 && block.Unwind is null && block.Handler == HandlerKind.None
            ? exit
            : null;
}
