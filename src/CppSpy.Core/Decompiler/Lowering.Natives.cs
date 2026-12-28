using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    private static bool LowerNativeHelper(LoweringContext context, Block block, CallStmt callStatement, RoleInfo? role)
    {
        if (role is { Role: RuntimeRole.MemoryBarrier })
        {
            KeepRegisters(context, block, callStatement);
            return true;
        }
        if (role is { Role: RuntimeRole.Throw, Name: RuntimeRoles.RaiseName })
        {
            TypeThrown(context, callStatement);
            return false;
        }
        if (role is not null || SlotArgument(context, callStatement) is not { } slot) return false;
        var x0 = callStatement.Outputs.FirstOrDefault(o => o.Class == RegClass.Int && o.Reg == 0);
        if (x0 is null)
        {
            RemoveCall(context, block, callStatement);
            return true;
        }
        ReplaceWith(context, block, callStatement, new Assign(x0, UsageExpr(context.Env, slot.Kind, slot.Index)), keepOthers: x0, callStatement.Outputs);
        return true;
    }

    private static (Il2CppProgram.UsageKind Kind, int Index)? SlotArgument(LoweringContext context, CallStmt callStatement) =>
        callStatement.RegArgs.Count > 0 && See(callStatement.RegArgs[0]) is Const { Value: var address } && context.Env.Slots.TryGetValue((ulong)address, out var slot)
            ? slot
            : null;

    private static void TypeThrown(LoweringContext context, CallStmt callStatement)
    {
        if (callStatement.RegArgs.Count == 0 || ExceptionType(context) is not { } exception) return;
        foreach (var argument in new[] { callStatement.RegArgs[0], See(callStatement.RegArgs[0]) })
            if (argument is VarRef { Var: var thrown } && !context.Types.ContainsKey(thrown)) context.Types[thrown] = exception;
    }

    private static CsType? ExceptionType(LoweringContext context)
    {
        for (int i = 0; i < context.P.Types.Length; i++)
            if (context.Model.IsSystemType(i, "Exception")) return context.Model.ToCs(new TypeRef { Code = Et.Class, TypeDef = i });
        return null;
    }

    private static void KeepRegisters(LoweringContext context, Block block, CallStmt callStatement)
    {
        var kept = new Dictionary<Var, Expr>();
        foreach (var output in callStatement.Outputs)
            kept[output] = PreservedInput(callStatement, output) ?? new Undef();
        block.Stmts.Remove(callStatement);
        Expr Apply(Expr expression) => ExprUtil.Map(expression, n => n is VarRef vr && kept.TryGetValue(vr.Var, out var value) ? value : n);
        foreach (var each in context.Fn.Blocks)
        {
            foreach (var statement in each.Stmts) statement.MapExprs(Apply);
            foreach (var phi in each.Phis)
                foreach (var predecessor in phi.Inputs.Keys.ToList()) phi.Inputs[predecessor] = Apply(phi.Inputs[predecessor]);
        }
    }

    internal static Expr? PreservedInput(CallStmt callStatement, Var output)
    {
        int index = output.Class switch
        {
            RegClass.Int when output.Reg is >= 0 and < 8 => output.Reg,
            RegClass.Int when output.Reg == 8 => 16,
            RegClass.Float when output.Reg is >= 0 and < 8 => 8 + output.Reg,
            _ => -1,
        };
        return index >= 0 && index < callStatement.RegArgs.Count ? callStatement.RegArgs[index] : null;
    }
}
