using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    public static bool RemoveUnusedClassInits(LoweringContext context)
    {
        var uses = new Dictionary<Var, int>();
        foreach (var block in context.Fn.Blocks)
        {
            foreach (var statement in block.Stmts) foreach (var operand in statement.Operands()) ExprUtil.CountVars(operand, uses);
            foreach (var phi in block.Phis) foreach (var input in phi.Inputs.Values) ExprUtil.CountVars(input, uses);
        }
        bool removed = false;
        foreach (var block in context.Fn.Blocks)
            removed |= block.Stmts.RemoveAll(statement => IsUnusedClassInit(context, statement, uses)) > 0;
        return removed;
    }

    internal static bool IsUnusedClassInit(LoweringContext context, Stmt statement, Dictionary<Var, int> uses) => statement switch
    {
        Assign assign => !uses.ContainsKey(assign.Dst) && IsTypeInfoHelperCall(context, assign.Value),
        ExprStmt exprStmt => IsTypeInfoHelperCall(context, exprStmt.Value),
        _ => false,
    };

    internal static bool IsTypeInfoHelperCall(LoweringContext context, Expr value) =>
        value is CallExpr { Target: DirectTarget, Args: [Const { Value: var slot }] } && context.Env.Slots.TryGetValue((ulong)slot, out var usage) && usage.Kind == Il2CppProgram.UsageKind.TypeInfo;
}
