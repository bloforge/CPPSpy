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
}
