using CppSpy.Core.Il2Cpp;

namespace CppSpy.Core.Decompiler;

public static partial class Il2CppLowering
{
    internal static ClassOf? RuntimeClass(LoweringContext context, Expr argument)
    {
        var seen = See(argument);
        if (seen is ClassOf known) return known;
        if (ClassArgument(context, seen) is ClassOf single) return single;
        if (seen is not CallExpr { Target: DirectTarget, Args: [Const { Value: var slot }, _, ..] }) return null;
        if (!context.Env.Slots.TryGetValue((ulong)slot, out var usage) || usage.Kind != Il2CppProgram.UsageKind.TypeInfo) return null;
        if (argument is VarRef { Var.Def: Assign { Value: CallExpr { Target: DirectTarget, Args: [Const { Value: var own }, _, ..] } defined } definition } && own == slot)
            definition.Value = defined with { Args = new List<Expr> { defined.Args[0] } };
        return new ClassOf(usage.Index);
    }

    internal static bool LowerMathCall(LoweringContext context, Block block, CallStmt callStatement, string name)
    {
        if (callStatement.IsTailCall || MathCalls.Lookup(name) is not { } math) return false;
        var args = new List<Expr>();
        for (int k = 0; k < math.Arity; k++)
        {
            if (8 + k >= callStatement.RegArgs.Count || callStatement.RegArgs[8 + k] is Undef) return false;
            args.Add(math.IsDouble ? callStatement.RegArgs[8 + k] : Scalar32(callStatement.RegArgs[8 + k]));
        }
        var value = new Intrinsic(name, args, math.IsDouble ? 64 : 32);
        var v0 = callStatement.Outputs.FirstOrDefault(o => o.Class == RegClass.Float && o.Reg == 0);
        if (v0 is null)
        {
            RemoveCall(context, block, callStatement);
            return true;
        }
        v0.Bits = value.Width;
        ReplaceWith(context, block, callStatement, new Assign(v0, value), keepOthers: v0, callStatement.Outputs);
        return true;
    }
}
